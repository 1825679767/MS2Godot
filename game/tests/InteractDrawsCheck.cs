using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/interact_draws.tscn) of the interact objects' state draws (CInteractMeshObject::vfunc_1 and
/// vfunc_3, world/FieldInteractDraws) on 02000284_bf, a field with interact actors whose kfm is a map model, interact meshes
/// and rows whose collision differs by state.
/// What the player should see: each interact actor drawn and playing its InitialSequence; an object whose row has a normal
/// collision blocking with a box from the load; in state 1 the actor plays its reactable sequence and the box follows the
/// reactable collision; in state 2 the object is gone from view and keeps its box; a removed object is gone with its box.
/// Then the watch towers of 99999906 (lookout tower actors, CInteractWatchTowerObject): a state change while the player is far
/// leaves the tower's sequence; within 2000 it plays its state's sequence (on in state 0, off otherwise), and away it keeps it.
/// The mesh swap on 02000284_bf (the buckets whose reactable model is another bucket, and the map whose entity has no model of
/// its own): the reactable model is hidden at the load and in state 0, drawn in place of the entity's own in state 1, both are
/// hidden in state 2, and state 0 brings the entity's own back.
/// The review fixes, each on a field of its own:
/// <list type="bullet">
/// <item>02000332_bf, 02020301_bf and 02000312_bf: a model that animates itself is a world/FieldProps node, the entity's own
/// (02000332_bf, 02020301_bf) or its reactable twin (02000312_bf, FieldBuilder.ReactableElsewhere). The nodes swap as the
/// instances do: the twin hidden (and not processed) at the load and in state 0, drawn in place of the own model in state 1,
/// both hidden in state 2; the NIF collision follows (02020301_bf: both models collide, 02000312_bf: only asset B). The props
/// are built after the states are bound, so a switch made before FieldProps builds its nodes holds.</item>
/// <item>52020001_qd: an object whose reactable model does not load has no twin and keeps its own collision.</item>
/// <item>02000024_bf and 02000011_bf: the NIF collision follows NifAsset (FieldBuilder.InteractCollider): the own model's
/// shapes in state 0, asset B's in state 1, kept through state 2.</item>
/// <item>02000011_bf and 02000024_bf: a fade target (Transparency) with a reactable model: a fade of the own model ends at the swap, the
/// reactable model fades in state 1, and in state 2 the hidden draws are not picked (no zero-basis transform is inverted).
/// With a renderer (not --headless) the same ray picks the drawn model in state 0.</item>
/// <item>02000348_bf: an interact mesh hidden at the load is drawn from its registration (its vfunc_3(0) sets IsVisible).</item>
/// <item>The field chests the server spawns (InteractObject mode 9, MS2InteractActor, scenestategame.cpp:6350-6366): the wooden
/// (11000004, interaction_chestA_01) and the rare (14000xxx, interaction_chestA_02) chest each get an actor under the field's
/// "Characters" at the add's position, drawn and playing Idle_A at state 1, Opened_A at state 0, hidden at state 2; a re-add of
/// the same name replaces the actor, and the remove frees it.</item>
/// </list>
/// Events only: nothing runs per frame. Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class InteractDrawsCheck : Node
{
    const string XBlock = "02000284_bf", TowerXBlock = "99999906";
    readonly List<string> fails = new();
    FieldBuilder fb;
    FieldNpcs fnpcs;
    Node3D people;
    LiveInteractObjects live;
    FieldInteractDraws draws;
    ModelBuilder builder;
    int frame;

    public override void _Ready()
    {
        try { Build(); }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    void Build()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var map = FieldMap.Load(packs, new FlatLibrary(packs), XBlock);
        fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        people = new Node3D { Name = "Characters" };
        AddChild(people);
        fnpcs = new FieldNpcs(packs, AssetIndex.For(packs), builder);
        fnpcs.PlaceActors(people, map);
        draws = new FieldInteractDraws(fb.InteractMeshDraws, fb.Colliders, fb.InteractReactableDraws, fb.InteractColliders);
        AddChild(draws.Fader);
        live = new LiveInteractObjects(new Host { Draws = draws }, InteractObjectTable.Shared(packs));
        live.Attach(map.Entities);
        draws.SpawnWith(fnpcs, people);
        draws.Bind(live, fnpcs.InteractActors);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (live == null || fails.Count > 0) { Done(); return; }
        if (++frame < 3) return;
        try { Check(); CheckMeshSwap(); CheckWatchTowers(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var (name, check) in new (string, Action)[]
                 {
                     ("drawn apart", CheckDrawnApart), ("no twin collision", CheckNoTwinCollision), ("collision", CheckCollisionSwap), ("fade", CheckFade), ("hidden at the load", CheckHiddenAtLoad),
                     ("spawned chests", CheckSpawnedChests), ("outline of every interact kind", CheckOutlineEveryKind),
                     ("noOutline on interact actors and meshes", CheckInteractNoOutline),
                     ("outline skips effects", CheckOutlineSkipsEffects), ("spawned mesh and swap outline", CheckSpawnedMeshAndSwapOutline),
                     ("spawned mesh draws (billboards, shimmer)", CheckSpawnedMeshDraws),
                     ("outline mask shader (269)", CheckOutlineMaskShader),
                 })
        {
            try { check(); }
            catch (Exception e) { fails.Add($"{name}: {e}"); }
        }
        Done();
    }

    sealed class Built
    {
        public FieldMap Map;
        public FieldBuilder Fb;
        public LiveInteractObjects Live;
        public FieldInteractDraws Draws;
        public FieldFade Fade;
        public FieldProps Props;
        /// <summary>The field's FieldProps clock (seconds), moved by hand.</summary>
        public double Now;
        public void State(LiveInteractObject o, byte state) =>
            Live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = o.Name, State = state, Kind = o.Kind });
    }

    /// <summary>A field as Field builds it for these: the animated props taken by world/FieldProps, the fade, the interact draws
    /// with their reactable draws and collision.</summary>
    Built BuildField(string xblock)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var b = new Built { Map = FieldMap.Load(packs, new FlatLibrary(packs), xblock) };
        b.Props = new FieldProps(builder);
        b.Props.Clock = () => b.Now;
        b.Fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { DrawsInstance = b.Props.TakesModel };
        foreach (var _ in b.Fb.BuildSteps(b.Map)) { }
        AddChild(b.Fb.World);
        b.Fade = new FieldFade(b.Fb.FadeDraws, () => null, () => null);
        AddChild(b.Fade);
        b.Draws = new FieldInteractDraws(b.Fb.InteractMeshDraws, b.Fb.Colliders, b.Fb.InteractReactableDraws, b.Fb.InteractColliders) { Fade = b.Fade };
        b.Draws.UseProps(b.Props, b.Fb.DrawnElsewhere, b.Fb.ReactableElsewhere);
        AddChild(b.Draws.Fader);
        b.Live = new LiveInteractObjects(new Host { Draws = b.Draws }, InteractObjectTable.Shared(packs));
        b.Live.Attach(b.Map.Entities);
        b.Draws.Bind(b.Live, null);
        // the animated props last (Field builds them with the contents): the load's switches wait for their nodes
        b.Props.Entities.AddRange(b.Fb.DrawnElsewhere);
        b.Props.NotReceiving.UnionWith(b.Fb.NotReceivingElsewhere);
        foreach (var (e, off) in b.Fb.LightOffElsewhere) b.Props.LightOff[e] = off;
        AddChild(b.Props.Build());
        return b;
    }

    /// <summary>
    /// The animated models' swap: on each field, every object with a reactable model whose own model or reactable twin is a
    /// world/FieldProps node draws one model at a time, its nodes shown (and processed) only while drawn, and its collision
    /// follows NifAsset. A node shown again has its controllers where the time it was hidden puts them, as the client's fresh
    /// clone of an APP_TIME model does (FieldProps.SetShown): the clock moves between the states and no frame runs, so each
    /// shown node's animation position is its position when hidden plus that time (looped or held as its cycle is).
    /// </summary>
    void CheckDrawnApart()
    {
        int timed = 0;
        foreach (var (xblock, wantCollision) in new[] { ("02000332_bf", false), ("02020301_bf", true), ("02000312_bf", true) })
        {
            var b = BuildField(xblock);
            var props = b.Live.All.Where(o => o.AssetType == 1 && o.AssetB.StartsWith("urn:llid:") && o.AssetB != o.AssetA
                                              && (b.Fb.DrawnElsewhere.Contains(o.Entity) || b.Fb.ReactableElsewhere.ContainsKey(o.Entity))).ToList();
            int own = props.Count(o => b.Fb.DrawnElsewhere.Contains(o.Entity)), twins = props.Count(o => b.Fb.ReactableElsewhere.ContainsKey(o.Entity));
            int collide = props.Count(o => b.Draws.Collision(o.Entity) != null);
            GD.Print($"interact draws check: {xblock} {props.Count} objects with a model drawn by FieldProps ({own} own, {twins} reactable twins), {collide} with a swapped collision, {b.Fb.ReactableNotDrawn} reactable models not drawn");
            if (props.Count == 0) { fails.Add($"{xblock}: no object with a reactable model drawn by FieldProps"); continue; }
            // the NIF collision, and so the swap of it, is only for a model with PhysXProp (FieldCollision.NifPhysX, 3a800db41): no
            // reactable interact mesh in the KMS or GMS2 data has it (0 of 331), so no collision swaps here and the swap-expected arm
            // (phys && wantCollision) is dormant in the data; one that had it would swap
            foreach (var o in props)
            {
                bool swaps = b.Draws.Collision(o.Entity) != null, phys = Ms2.Ui.FieldCollision.NifPhysX(o.Entity);
                if (swaps != (phys && wantCollision)) fails.Add($"{o.Name} ({xblock}): swapped collision {swaps}, PhysXProp {phys}");
            }
            foreach (var o in props)
            {
                var e = o.Entity;
                var twin = b.Draws.ReactableProp(e);
                if (twin == null && !b.Fb.InteractReactableDraws.ContainsKey(e)) { fails.Add($"{o.Name} ({xblock}): no reactable twin"); continue; }
                var since = new Dictionary<FieldEntity, (double Pos, double At, bool Shown)>();
                void Want(string when, bool wantOwn, bool wantB, bool onB)
                {
                    bool? ownShown = b.Draws.ShownOwn(e), bShown = b.Draws.ShownReactable(e);
                    if (ownShown != null && ownShown != wantOwn) fails.Add($"{o.Name} ({xblock}) {when}: its own model drawn {ownShown}, want {wantOwn}");
                    if (bShown != wantB) fails.Add($"{o.Name} ({xblock}) {when}: its reactable model drawn {bShown?.ToString() ?? "none"}, want {wantB}");
                    foreach (var (who, ent, want) in new[] { ("own", b.Fb.DrawnElsewhere.Contains(e) ? e : null, wantOwn), ("reactable", twin, wantB) })
                    {
                        if (ent == null) continue;
                        var node = b.Props.NodeOf(ent);
                        if (node == null) { fails.Add($"{o.Name} ({xblock}) {when}: FieldProps built no node for its {who} model"); continue; }
                        bool processed = node.ProcessMode != ProcessModeEnum.Disabled;
                        if (node.Visible != want || processed != want)
                            fails.Add($"{o.Name} ({xblock}) {when}: its {who} model's node visible {node.Visible}, processed {processed}, want {want}");
                        var player = node.GetNodeOrNull<AnimationPlayer>("Model/AnimationPlayer");
                        if (player == null || !player.IsPlaying()) continue;   // no controllers, or frozen (a static entity)
                        double pos = player.CurrentAnimationPosition;
                        if (since.TryGetValue(ent, out var was) && !was.Shown && want)
                        {
                            var anim = player.GetAnimation(player.CurrentAnimation);
                            double len = anim.Length, wantPos = was.Pos + (b.Now - was.At);
                            if (anim.LoopMode == Godot.Animation.LoopModeEnum.Pingpong) { since[ent] = (pos, b.Now, want); continue; }
                            wantPos = anim.LoopMode == Godot.Animation.LoopModeEnum.Linear ? Mathf.PosMod(wantPos, len) : Math.Min(wantPos, len);
                            double off = Math.Abs(pos - wantPos);
                            if (anim.LoopMode == Godot.Animation.LoopModeEnum.Linear) off = Math.Min(off, len - off);
                            if (off > 1e-3)
                                fails.Add($"{o.Name} ({xblock}) {when}: its {who} model's controllers at {pos:0.###} s, want {wantPos:0.###} s (at {was.Pos:0.###} s when hidden, {b.Now - was.At:0.###} s ago)");
                            if (Math.Abs(wantPos - was.Pos) > 1e-3) timed++;
                        }
                        // a node hidden at the load has been hidden since the field was built, at clock 0
                        if (!since.TryGetValue(ent, out was)) since[ent] = (pos, want ? b.Now : 0, want);
                        else if (was.Shown || want) since[ent] = (pos, b.Now, want);
                    }
                    if (b.Draws.Collision(e) is { } col && (col.OnB != onB || col.A != null && col.A.Body.CollisionLayer > 0 == onB
                                                            || col.B != null && col.B.Body.CollisionLayer > 0 != onB))
                        fails.Add($"{o.Name} ({xblock}) {when}: the collision is not the {(onB ? "reactable" : "own")} model's (own in the world {col.A?.Body.CollisionLayer > 0}, reactable {col.B?.Body.CollisionLayer > 0})");
                }
                Want("at the load", true, false, false);
                b.Now += 0.37; b.State(o, 1); Want("state 1", false, true, true);
                b.Now += 0.61; b.State(o, 2); Want("state 2", false, false, true);
                b.Now += 0.29; b.State(o, 0); Want("state 0", true, false, false);
            }
        }
        GD.Print($"interact draws check: {timed} animated models shown again with their controllers moved on by the time hidden");
        if (timed == 0) fails.Add("no animated model shown again had its controllers moved on");
    }

    /// <summary>52020001_qd: every object with a reactable model has its twin (the robot KFM loads since f8ac74a0d, none is left
    /// without one); an object that has none would keep its own model's collision, which the loop after the assert reports.</summary>
    void CheckNoTwinCollision()
    {
        var b = BuildField("52020001_qd");
        var noTwin = b.Live.All.Where(o => o.AssetType == 1 && o.AssetB.StartsWith("urn:llid:") && o.AssetB != o.AssetA
                                           && !b.Fb.InteractReactableDraws.ContainsKey(o.Entity) && b.Draws.ReactableProp(o.Entity) == null).ToList();
        GD.Print($"interact draws check: 52020001_qd {noTwin.Count} objects with a reactable model and no twin, {b.Fb.ReactableNotDrawn} reactable models not drawn");
        // the robot KFM that did not load here has loaded since f8ac74a0d: its object has a twin now, so none may be left without
        // one, and the object must still be there with its twin
        var reactable = b.Live.All.Where(o => o.AssetType == 1 && o.AssetB.StartsWith("urn:llid:") && o.AssetB != o.AssetA).ToList();
        if (reactable.Count == 0) { fails.Add("52020001_qd: no object with a reactable model"); return; }
        if (noTwin.Count > 0) fails.Add($"52020001_qd: {noTwin.Count} objects with a reactable model and no twin: {string.Join(",", noTwin.Select(o => o.Name))}");
        // a diagnostic if the twin is lost again: an object with no twin keeps its own model's collision (no swap)
        foreach (var o in noTwin)
            foreach (byte state in new byte[] { 1, 2, 0 })
            {
                b.State(o, state);
                if (b.Draws.Collision(o.Entity) is { } col)
                {
                    fails.Add($"{o.Name} (52020001_qd): no reactable twin but a swapped collision in state {state} (own body {col.A != null}, reactable in the world {col.B?.Body.CollisionLayer > 0})");
                    break;
                }
            }
    }

    /// <summary>The NIF collision follows NifAsset: 02000024_bf (both models collide) and 02000011_bf (only asset B does).</summary>
    void CheckCollisionSwap()
    {
        foreach (var (xblock, wantA) in new[] { ("02000024_bf", true), ("02000011_bf", false) })
        {
            var b = BuildField(xblock);
            var list = b.Live.All.Where(o => b.Draws.Collision(o.Entity) is { B: not null }).ToList();
            int withA = list.Count(o => b.Draws.Collision(o.Entity).A != null);
            GD.Print($"interact draws check: {xblock} {b.Fb.ReactableColliders} reactable colliders, {list.Count} objects with them ({withA} with their own model's too)");
            // only a model with PhysXProp has NIF collision (3a800db41), and no reactable interact mesh of these fields has it (none in
            // the KMS or GMS2 data, 0 of 331): they have no reactable colliders and no swap, so the swap steps below are dormant in
            // the data and run only for a model that has it
            bool anyPhys = b.Live.All.Any(o => o.AssetType == 1 && o.AssetB.StartsWith("urn:llid:") && o.AssetB != o.AssetA && Ms2.Ui.FieldCollision.NifPhysX(o.Entity));
            if (!anyPhys)
            {
                if (list.Count != 0 || b.Fb.ReactableColliders != 0) fails.Add($"{xblock}: {list.Count} objects with reactable collision, {b.Fb.ReactableColliders} reactable colliders, none has PhysXProp");
                continue;
            }
            if (list.Count == 0 || wantA && withA == 0 || !wantA && withA == list.Count) { fails.Add($"{xblock}: {list.Count} objects with reactable collision, {withA} with their own"); continue; }
            void Expect(LiveInteractObject o, string when, bool onB)
            {
                var c = b.Draws.Collision(o.Entity);
                if (c.A != null && (c.A.Body.CollisionLayer != 0) == onB) fails.Add($"{xblock} {o.Name}: {when}: its own model's shapes in the world {c.A.Body.CollisionLayer != 0}");
                if ((c.B.Body.CollisionLayer != 0) != onB) fails.Add($"{xblock} {o.Name}: {when}: asset B's shapes in the world {c.B.Body.CollisionLayer != 0}");
                if (c.B.Body.CollisionLayer != 0 && c.B.Body.CollisionLayer != 1u << c.B.Group) fails.Add($"{xblock} {o.Name}: {when}: asset B's layer {c.B.Body.CollisionLayer}, not its group {c.B.Group}");
            }
            foreach (var o in list)
            {
                if (o.State == 0) Expect(o, "the load", false);
                b.State(o, 1);
                Expect(o, "state 1", true);
                b.State(o, 2);
                Expect(o, "state 2", true);
                b.State(o, 0);
                Expect(o, "state 0", false);
            }
        }
    }

    /// <summary>02000011_bf and 02000024_bf: BGTransparencyMgr (world/FieldFade) on fade targets with a reactable model, with
    /// and without a model of their own.</summary>
    void CheckFade()
    {
        int own = 0, ownless = 0;
        foreach (var xblock in new[] { "02000011_bf", "02000024_bf" }) CheckFade(xblock, ref own, ref ownless);
        if (own == 0 || ownless == 0) fails.Add($"fade: {own} fade targets with both models, {ownless} with the reactable one only: both kinds wanted");
    }

    void CheckFade(string xblock, ref int ownCount, ref int ownlessCount)
    {
        var b = BuildField(xblock);
        bool rendered = DisplayServer.GetName() != "headless";
        var list = b.Live.All.Where(o => b.Fb.FadeDraws.ContainsKey(o.Entity) && b.Fb.InteractReactableDraws.ContainsKey(o.Entity)).ToList();
        var both = list.Where(o => b.Fb.InteractMeshDraws.ContainsKey(o.Entity)).ToList();
        ownCount += both.Count;
        ownlessCount += list.Count - both.Count;
        GD.Print($"interact draws check: {xblock} {list.Count} fade targets with a reactable model ({both.Count} with a model of their own), rendered {rendered}");
        if (list.Count == 0) return;
        bool IsOwn(LiveInteractObject o, FieldBuilder.FadeDraw d) => b.Fb.InteractMeshDraws[o.Entity].Any(x => x.Mm == d.Mm && x.Index == d.Index);
        bool IsB(LiveInteractObject o, FieldBuilder.FadeDraw d) => b.Fb.InteractReactableDraws[o.Entity].Any(x => x.Mm == d.Mm && x.Index == d.Index);
        foreach (var o in list)
        {
            var e = o.Entity;
            var at = FieldBuilder.ToGodotPoint(o.Position);
            Vector3 from = at + Vector3.Up * 5000, dir = Vector3.Down;
            if (b.Fb.InteractMeshDraws.ContainsKey(e))
            {
                if (rendered && !b.Fade.Picks(e, from, dir)) fails.Add($"{o.Name}: state 0: the ray down onto it picks nothing");
                b.Fade.FadeOutNow(e);
                var f = b.Fade.Fading(e);
                if (f.Count == 0 || f.Any(d => !IsOwn(o, d))) fails.Add($"{o.Name}: state 0: the fade holds {f.Count} draws, not its own model's");
            }
            b.State(o, 1);
            if (b.Fade.Fading(e).Count != 0) fails.Add($"{o.Name}: state 1: a fade of its own model goes on after the swap");
            if (b.Draws.ShownOwn(e) == true || b.Draws.ShownReactable(e) != true) fails.Add($"{o.Name}: state 1: own drawn {b.Draws.ShownOwn(e)}, reactable {b.Draws.ShownReactable(e)}");
            b.Fade.FadeOutNow(e);
            var fb1 = b.Fade.Fading(e);
            if (fb1.Count == 0 || fb1.Any(d => !IsB(o, d))) fails.Add($"{o.Name}: state 1: the fade holds {fb1.Count} draws, not asset B's");
            b.State(o, 2);
            if (b.Fade.Fading(e).Count != 0) fails.Add($"{o.Name}: state 2: a fade goes on while hidden");
            if (b.Fade.Picks(e, from, dir)) fails.Add($"{o.Name}: state 2: a hidden draw is picked");
            b.Fade.FadeOutNow(e);
            if (b.Fade.Fading(e).Count != 0) fails.Add($"{o.Name}: state 2: a hidden draw fades");
            b.State(o, 0);
        }
        GD.Print($"interact draws check: {xblock} {list.Count} fade targets through the fade in state 0, the swap, the fade in state 1 and state 2");
    }

    /// <summary>
    /// The whole list: the highlight (CInteractObject::SetVisible's SetEntityHighlight, interactobject.cpp:485-494) outlines every
    /// interact object kind that has a drawn model, not only the MS2InteractMesh and MS2InteractActor ones. On the fields that
    /// hold the kinds (the ranking boards and guild posters, the telescopes, the UI objects, the meshes and gathering objects),
    /// each registered object that is not a spawned actor gets outline copies when highlighted, and none once it is not.
    /// </summary>
    void CheckOutlineEveryKind()
    {
        var kinds = new SortedDictionary<int, int>();
        foreach (var xblock in new[] { "02000001_tw_tria", "02000036_tw", "02000100_tw_kerningcity", "02000217_bf", "66100001_gd", "66100003_gd", "02000284_bf" })
        {
            var b = BuildField(xblock);
            var cam = new Camera3D();
            AddChild(cam);
            b.Draws.OutlineParent = b.Fb.Visuals;
            b.Draws.Outline = OutlinePass.Attach(this, cam);
            b.Draws.OutlineOnlyDraws = b.Fb.InteractOutlineDraws;
            int n = 0;
            // an interact mesh whose asset A is empty draws nothing in state 0 (asset B shows in state 1): nothing to outline
            foreach (var o in b.Live.All.Where(o => o.Entity != null && o.AssetType != 2 && b.Draws.Shown(o.Entity) != false))
            {
                int before = b.Draws.OutlineCopies;
                b.Draws.Highlight(o, true);
                int copies = b.Draws.OutlineCopies - before;
                // the local player's copies (none here) come with the first outline; an object's own are its drawn instances
                if (copies <= 0) fails.Add($"outline: {xblock} {o.Name} (kind {o.Kind}, flat {o.Entity.Flat?.Name}) has no outline copy when highlighted (state {o.State})");
                b.Draws.Highlight(o, false);
                if (b.Draws.OutlineCopies != before) fails.Add($"outline: {xblock} {o.Name} keeps outline copies after the highlight ends");
                kinds[o.Kind] = kinds.GetValueOrDefault(o.Kind) + 1;
                n++;
            }
            GD.Print($"interact draws check: {xblock} {n} interact objects outlined and cleared");
        }
        foreach (var kind in new[] { InteractObjectMessage.KindDisplayImage, InteractObjectMessage.KindGuildPoster })
            if (!kinds.ContainsKey(kind)) fails.Add($"outline: no object of kind {kind} on the checked fields");
        GD.Print("interact draws check: outlined kinds " + string.Join(", ", kinds.Select(kv => $"{kv.Key}x{kv.Value}")));
    }

    /// <summary>
    /// GitHub issue #176: Dance Dance Stop floor lights (ke_in_funct_light_a02.kfm on 61000008_me / 61000022_me) and other
    /// interact actors and meshes with "noOutline" UserPropBuffer subtrees (FUN_141b71f20 @0x141b71f20, util.cpp:1407-1409):
    /// highlighting a lit floor light must outline only its ground puck (ke_in_prop_light_A02), skipping the 5.4x-scaled
    /// Cone03 glow disc (Editable Poly, tagged noOutline). Also checks every distinct interact actor model on 61000022_me
    /// and a MultiMesh MS2InteractMesh with a noOutline subtree (02020301_bf, ks_quest_detonator_a02.nif).
    /// </summary>
    void CheckInteractNoOutline()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var flats = new FlatLibrary(packs);
        var assets = AssetIndex.For(packs);
        var table = InteractObjectTable.Shared(packs);

        static void AuditActorOutlines(Node root, out int drawnRegular, out int drawnNoOutline, out int outlinedRegular, out int outlinedNoOutline,
            List<(string Name, bool NoOutline, int Copies)> details = null)
        {
            int reg = 0, noOut = 0, outReg = 0, outNoOut = 0;
            void Walk(Node n)
            {
                if (n is MeshInstance3D mi && mi.Mesh != null
                    && (mi.Layers & (GlowPass.Bit | OutlinePass.Bit | Field.ShimmerLayer)) == 0
                    && mi.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly)
                {
                    int copies = 0;
                    for (int i = 0; i < mi.GetChildCount(); i++)
                        if (mi.GetChild(i) is MeshInstance3D { Layers: OutlinePass.Bit } c && !c.IsQueuedForDeletion()) copies++;
                    bool isNoOut = ModelBuilder.IsNoOutline(mi.Mesh);
                    details?.Add((mi.Name.ToString(), isNoOut, copies));
                    if (isNoOut) { noOut++; outNoOut += copies; }
                    else { reg++; outReg += copies; }
                }
                for (int i = 0; i < n.GetChildCount(); i++) Walk(n.GetChild(i));
            }
            Walk(root);
            drawnRegular = reg; drawnNoOutline = noOut; outlinedRegular = outReg; outlinedNoOutline = outNoOut;
        }

        int ddsLightsChecked = 0, actorModelsChecked = 0, actorNoOutlineSkipped = 0;
        var details = new List<(string Name, bool NoOutline, int Copies)>();
        foreach (var xblock in new[] { "61000008_me", "61000022_me" })
        {
            var map = FieldMap.Load(packs, flats, xblock);
            var people = new Node3D { Name = "NoOutline_" + xblock };
            AddChild(people);
            var anpcs = new FieldNpcs(packs, assets, builder);
            anpcs.PlaceActors(people, map);
            var adraws = new FieldInteractDraws(new Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>>(), null);
            AddChild(adraws.Fader);
            var cam = new Camera3D();
            AddChild(cam);
            adraws.Outline = OutlinePass.Attach(this, cam);
            var alive = new LiveInteractObjects(new Host { Draws = adraws }, table);
            alive.Attach(map.Entities);
            adraws.Bind(alive, anpcs.InteractActors);

            var seenKfm = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in alive.All)
            {
                if (o.Entity == null || o.AssetType != 2 || !anpcs.InteractActors.TryGetValue(o.Entity, out var actor)) continue;
                var kfm = o.Entity.Get("KfmAsset") ?? "";
                if (!seenKfm.Add(kfm)) continue;

                // state 1 plays the reactable sequence (e.g. ke_in_funct_light_A02_on where Cone03 scales 5.403x)
                alive.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = o.Name, State = 1, Kind = o.Kind });
                int before = adraws.OutlineCopies;
                adraws.Highlight(o, true);
                details.Clear();
                AuditActorOutlines(actor.Root, out int reg, out int noOut, out int outReg, out int outNoOut, details);
                int added = adraws.OutlineCopies - before;
                if (outNoOut != 0)
                    fails.Add($"noOutline: {xblock} {o.Name} outlined {outNoOut} of {noOut} noOutline meshes");
                if (outReg != reg || added != reg)
                    fails.Add($"noOutline: {xblock} {o.Name} outlined {outReg}/{reg} regular meshes (copies added {added})");
                var (_, kfmEntry) = assets.Resolve(kfm);
                if (kfmEntry != null && kfmEntry.Contains("ke_in_funct_light_a02", StringComparison.OrdinalIgnoreCase))
                {
                    var puck = details.Where(d => d.Name == "ke_in_prop_light_A02").ToList();
                    var glow = details.Where(d => d.Name == "Editable Poly").ToList();
                    if (puck.Count != 1 || puck[0].NoOutline || puck[0].Copies != 1)
                        fails.Add($"noOutline: {xblock} {o.Name} expected ke_in_prop_light_A02 outlined (1 copy, noOutline=false), got {puck.Count} matches");
                    if (glow.Count != 1 || !glow[0].NoOutline || glow[0].Copies != 0)
                        fails.Add($"noOutline: {xblock} {o.Name} expected Editable Poly skipped (0 copies, noOutline=true), got {glow.Count} matches");
                    ddsLightsChecked++;
                }
                adraws.Highlight(o, false);
                if (adraws.OutlineCopies != before)
                    fails.Add($"noOutline: {xblock} {o.Name} kept outline copies after highlight off");
                actorModelsChecked++;
                actorNoOutlineSkipped += noOut;
            }
        }
        if (ddsLightsChecked < 2) fails.Add($"noOutline: expected ke_in_funct_light_a02 checked on 61000008_me and 61000022_me, got {ddsLightsChecked}");

        // MultiMesh MS2InteractMesh with a noOutline subtree (02020301_bf, ks_quest_detonator_a02.nif: 2 of 5 meshes noOutline)
        var mb = BuildField("02020301_bf");
        var mcam = new Camera3D();
        AddChild(mcam);
        mb.Draws.OutlineParent = mb.Fb.Visuals;
        mb.Draws.Outline = OutlinePass.Attach(this, mcam);
        mb.Draws.OutlineOnlyDraws = mb.Fb.InteractOutlineDraws;
        int meshChecked = 0, meshSkipped = 0;
        foreach (var o in mb.Live.All)
        {
            if (o.Entity == null || o.AssetType != 1 || !mb.Fb.InteractMeshDraws.TryGetValue(o.Entity, out var list)) continue;
            int noOut = list.Count(d => ModelBuilder.IsNoOutline(d.Mm.Mesh));
            if (noOut == 0) continue;
            int reg = list.Count - noOut;
            mb.State(o, 0);
            int before = mb.Draws.OutlineCopies;
            mb.Draws.Highlight(o, true);
            int added = mb.Draws.OutlineCopies - before;
            int visualCopies = 0, leakedNoOutline = 0;
            for (int i = 0; i < mb.Fb.Visuals.GetChildCount(); i++)
            {
                if (mb.Fb.Visuals.GetChild(i) is MeshInstance3D { Layers: OutlinePass.Bit } c && !c.IsQueuedForDeletion())
                {
                    visualCopies++;
                    if (ModelBuilder.IsNoOutline(c.Mesh)) leakedNoOutline++;
                }
            }
            if (added != reg || visualCopies != reg)
                fails.Add($"noOutline: 02020301_bf {o.Name} added {added} outline copies ({visualCopies} under Visuals), want {reg} (skipping {noOut} noOutline)");
            if (leakedNoOutline != 0)
                fails.Add($"noOutline: 02020301_bf {o.Name} added {leakedNoOutline} noOutline copies under Visuals");
            mb.Draws.Highlight(o, false);
            if (mb.Draws.OutlineCopies != before)
                fails.Add($"noOutline: 02020301_bf {o.Name} kept outline copies after highlight off");
            meshChecked++;
            meshSkipped += noOut;
            break;
        }
        if (meshChecked == 0) fails.Add("noOutline: 02020301_bf had no MultiMesh MS2InteractMesh with a noOutline mesh");
        GD.Print($"interact draws check: noOutline verified on {actorModelsChecked} actor models ({ddsLightsChecked} Dance Dance Stop lights, {actorNoOutlineSkipped} noOutline skipped) and {meshChecked} MultiMesh interact mesh ({meshSkipped} noOutline skipped)");
    }

    static int CountOutlines(Node n)
    {
        if (n == null || !GodotObject.IsInstanceValid(n)) return 0;
        int total = n is MeshInstance3D { Layers: OutlinePass.Bit } && !n.IsQueuedForDeletion() ? 1 : 0;
        for (int i = 0, c = n.GetChildCount(); i < c; i++) total += CountOutlines(n.GetChild(i));
        return total;
    }

    static int CountMeshes(Node n)
    {
        if (n == null || !GodotObject.IsInstanceValid(n)) return 0;
        int total = n is MeshInstance3D { Mesh: not null } mi && (mi.Layers & (GlowPass.Bit | OutlinePass.Bit | Field.ShimmerLayer)) == 0
            && mi.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly && !n.IsQueuedForDeletion() ? 1 : 0;
        for (int i = 0, c = n.GetChildCount(); i < c; i++) total += CountMeshes(n.GetChild(i));
        return total;
    }

    /// <summary>
    /// CollectOutlineTargets (@0x1414d39a0, ms2outlinepreprocessor.cpp:229-254) walks only the local player's own entity scene
    /// graph and skips EffectNode (weapon enchant glows, mantle/equip idle effects, swooshes, buff/skill effects, effect dummies)
    /// and NiPSParticleSystem; CObjectShadow (unit_14160fb10.cpp:412-413), Ridee (ridee.cpp:411-536) and CEffectObject
    /// (nifeffectparam.cpp:685-693) are not under the player's entity scene graph at all. Other outlined owners sharing
    /// CopyMeshes / CopyInstances (placed function cubes, interact actors) must skip the same subtrees.
    /// </summary>
    void CheckOutlineSkipsEffects()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var md = mb.LoadModel("male/m_body.nif");
        var visual = mb.Build(md, "Male");
        var anim = visual.GetNode<AnimationPlayer>("Model/AnimationPlayer");
        var pc = Player.Create(visual, anim, new Movement.NxController.FaceGrids());
        AddChild(pc);

        // dress with a real +15 glowing weapon (itemenchant_RH_*) and a real mantle with idle NIF effects (itemfx_*)
        var applier = new EquipApplier(packs, mb) { EnchantGlow = true };
        var prevEnchantShown = EquipApplier.EnchantEffectShown;
        EquipApplier.EnchantEffectShown = () => true;
        try
        {
            int weaponId = 0;
            foreach (int prefix in Enumerable.Range(130, 30))
            {
                string entry = $"itemmodel/{prefix}.xml";
                IEnumerable<int> ids = packs.Exists("Xml", entry)
                    ? PackXml.Parse(packs.Read("Xml", entry)).Descendants("ItemModel").Select(e => (int)e.Attribute("id"))
                    : PerFileTable.ItemModels(packs, prefix)?.Descendants("ItemModel").Select(e => (int)e.Attribute("id")) ?? Enumerable.Empty<int>();
                foreach (int id in ids.Where(i => i / 100000 == prefix).Take(4))
                {
                    var probe = mb.Build(md, "Probe"); AddChild(probe);
                    applier.Apply(probe, md, 0, new[] { new EquipItem { Id = id, Uid = id, Slot = EquipSlot.RH, Enchant = new ItemEnchant { Level = 15 } } });
                    if (applier.GlowNodes(probe) > 0) { weaponId = id; probe.Free(); break; }
                    probe.Free();
                }
                if (weaponId != 0) break;
            }
            if (weaponId == 0) { fails.Add("outline effects: no glowing weapon found in data"); pc.QueueFree(); return; }
            const int MantleNif = 11850083;    // floria fairy mantle (slot 1 idle effect NIFs on wing bones, both KMS2 and GMS2)
            const int MantleSwoosh = 11850165; // moon rabbit cape (slot 1 idle swoosh, both KMS2 and GMS2)
            var weaponItem = new EquipItem { Id = weaponId, Uid = weaponId, Slot = EquipSlot.RH, Enchant = new ItemEnchant { Level = 15 } };
            var mantleItem = new EquipItem { Id = MantleNif, Uid = MantleNif, Slot = EquipSlot.MT };

            static List<MeshInstance3D> NonEffectMeshes(Node root)
            {
                var result = new List<MeshInstance3D>();
                void Walk(Node n)
                {
                    if (n == null || !GodotObject.IsInstanceValid(n) || n.IsQueuedForDeletion()) return;
                    if (ModelBuilder.IsEffectNode(n) || n is EffectInstance or EffectObjectNode or EffectDummyNode3D or EffectBoneNode3D or Ui.SeparateNode3D or SwooshEffect or BeamEffect or LightningEffect or BlobShadow or GpuParticles3D or CpuParticles3D) return;
                    if (n is MeshInstance3D { Mesh: not null } mi && (mi.Layers & (GlowPass.Bit | OutlinePass.Bit | Field.ShimmerLayer)) == 0
                        && mi.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly && !ModelBuilder.IsNoOutline(mi.Mesh))
                        result.Add(mi);
                    for (int i = 0, c = n.GetChildCount(); i < c; i++) Walk(n.GetChild(i));
                }
                Walk(root);
                return result;
            }

            var bodyMeshes = new HashSet<MeshInstance3D>(NonEffectMeshes(visual));
            applier.Apply(visual, md, 0, new[] { weaponItem });
            var weaponMeshes = NonEffectMeshes(visual).Where(m => !bodyMeshes.Contains(m)).ToList();
            applier.Reapply(visual, new[] { weaponItem, mantleItem });
            var weaponSet = new HashSet<MeshInstance3D>(weaponMeshes);
            var mantleMeshes = NonEffectMeshes(visual).Where(m => !bodyMeshes.Contains(m) && !weaponSet.Contains(m)).ToList();
            if (weaponMeshes.Count == 0) fails.Add($"outline effects: weapon {weaponId} added no own meshes");
            if (mantleMeshes.Count == 0) fails.Add($"outline effects: mantle {MantleNif} added no own meshes");

            var enchantNodes = visual.FindChildren("itemenchant_*", "", true, false).ToList();
            var mantleFxNodes = visual.FindChildren($"itemfx_{MantleNif}_*", "", true, false).ToList();
            int enchantMeshes = enchantNodes.Sum(CountMeshes);
            int mantleFxMeshes = mantleFxNodes.Sum(CountMeshes);
            if (enchantMeshes == 0) fails.Add($"outline effects: weapon {weaponId} +15 produced no enchant effect meshes");
            if (mantleFxMeshes == 0) fails.Add($"outline effects: mantle {MantleNif} produced no idle effect meshes");

            // also attach a CarriedModel on Extra_Point01 (non-skipped), a 0x400 particle-flagged mesh (skipped),
            // plus buff EffectInstance, EffectDummyNode3D, EffectBoneNode3D, SeparateNode3D, EffectObjectNode,
            // BlobShadow, GpuParticles3D, CpuParticles3D, and a Mount under pc
            var skel = visual.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);
            var box = new BoxMesh { Size = Vector3.One };

            int carryBone = skel.FindBone(Look.CarriedModel.Point);
            if (carryBone < 0) fails.Add($"outline effects: body skeleton lacks {Look.CarriedModel.Point}");
            var carryAtt = new BoneAttachment3D { Name = "CubeGuide2_attach", BoneName = Look.CarriedModel.Point };
            var carryModel = new Node3D { Name = "CubeGuide2" };
            var carryMesh = new MeshInstance3D { Name = "CarryMesh", Mesh = box };
            carryModel.AddChild(carryMesh);
            carryAtt.AddChild(carryModel);
            skel.AddChild(carryAtt);

            var flag400Mesh = new ArrayMesh();
            ModelBuilder.TagMaterialType(flag400Mesh, new ModelMesh { Flags = 0x400 });
            var flag400Mi = new MeshInstance3D { Name = "Flag400Mesh", Mesh = flag400Mesh };
            skel.AddChild(flag400Mi);
            if (!ModelBuilder.IsNoOutline(flag400Mesh)) fails.Add("outline effects: 0x400-flag mesh was not tagged NoOutlineMeta");

            // buff/skill EffectInstance attached under visual
            string fxNif = packs.List("Resource/Model/Effect").First(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase));
            var fxScene = EffectScene.Load(NifFile.Load(mb.Spec, packs.Read("Resource/Model/Effect", fxNif)));
            var buffFx = new EffectInstance(fxScene, mb, 100f, 1) { Name = "BuffFx" };
            buffFx.AddChild(new MeshInstance3D { Name = "BuffPlane", Mesh = box });
            var fxBone = new EffectBoneNode3D { Name = "fx_Bip01", BoneName = skel.GetBoneName(0), Bone = 0 };
            fxBone.AddChild(buffFx);
            skel.AddChild(fxBone);

            var fxDummy = new EffectDummyNode3D { Name = "fxd_Eff_Body" };
            fxDummy.AddChild(new MeshInstance3D { Name = "DummyPlane", Mesh = box });
            skel.AddChild(fxDummy);

            var sep = new Ui.SeparateNode3D(true, false, false) { Name = "SeparateFx" };
            sep.AddChild(new MeshInstance3D { Name = "SepPlane", Mesh = box });
            skel.AddChild(sep);

            var eoModel = EffectObjectModel.Get(packs, mb, "11001560_M_Vision");
            var eo = eoModel != null ? new EffectObjectNode(packs, mb, eoModel, new EffectPart(), null, -1f) { Name = "SkillEffectObj" } : null;
            if (eo != null)
            {
                eo.AddChild(new MeshInstance3D { Name = "EoMesh", Mesh = box });
                skel.AddChild(eo);
            }

            var gpuP = new GpuParticles3D { Name = "GpuParticles" };
            gpuP.AddChild(new MeshInstance3D { Name = "GpuChild", Mesh = box });
            skel.AddChild(gpuP);

            var cpuP = new CpuParticles3D { Name = "CpuParticles" };
            cpuP.AddChild(new MeshInstance3D { Name = "CpuChild", Mesh = box });
            skel.AddChild(cpuP);

            // BlobShadow under pc (as FieldShadows.Character adds it)
            BlobShadow.Load(packs);
            var shadow = BlobShadow.Add(pc, 100f, 3f);
            if (shadow == null) fails.Add("outline effects: BlobShadow.Add returned null");

            // Mount under pc (as Player.RideOn adds Mount.Visual + its BlobShadow + loop EffectInstance)
            Mount mount = null;
            try { mount = Mount.Load(packs, mb, 20910003); } catch { }
            if (mount != null)
            {
                pc.AddChild(mount.Visual);
                BlobShadow.Add(mount.Visual, 100f, 1f);
                var mfx = new EffectInstance(fxScene, mb, 100f, 2) { Name = "MountLoopFx" };
                mfx.AddChild(new MeshInstance3D { Name = "MountFxPlane", Mesh = box });
                mount.Visual.AddChild(mfx);
            }

            // check with Player = () => pc.Visual (matching Field.cs and client CollectOutlineTargets walking MyPC's entity only)
            var cam = new Camera3D();
            AddChild(cam);
            var targetMesh = new MeshInstance3D { Name = "PlacedTarget", Mesh = box };
            var placedRoot = new Node3D { Name = "PlacedCube" };
            placedRoot.AddChild(targetMesh);
            var placedFx = new EffectInstance(fxScene, mb, 100f, 3) { Name = "PlacedFx" };
            placedFx.AddChild(new MeshInstance3D { Name = "PlacedFxPlane", Mesh = box });
            placedRoot.AddChild(placedFx);
            var placedShadow = BlobShadow.Add(placedRoot, 80f, 1f);
            var placedMm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = box, InstanceCount = 1 };
            InstanceRows.SetTransform(placedMm, 0, Transform3D.Identity);
            placedRoot.AddChild(new MultiMeshInstance3D { Name = "PlacedMmi", Multimesh = placedMm });
            var placedFxMmi = new EffectInstance(fxScene, mb, 100f, 4) { Name = "PlacedFxMmiHolder" };
            placedFxMmi.AddChild(new MultiMeshInstance3D { Name = "PlacedFxMmi", Multimesh = placedMm });
            placedRoot.AddChild(placedFxMmi);
            AddChild(placedRoot);

            var testDraws = new FieldInteractDraws(new Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>>(), null)
            {
                OutlineParent = placedRoot,
                Outline = OutlinePass.Attach(this, cam),
                Player = () => pc.Visual,
                PlacedNode = k => k == 1 ? placedRoot : null,
            };
            AddChild(testDraws.Fader);
            testDraws.HighlightPlaced(1, true);

            static int OwnOutline(MeshInstance3D mi)
            {
                int n = 0;
                for (int i = 0, c = mi.GetChildCount(); i < c; i++)
                    if (mi.GetChild(i) is MeshInstance3D { Layers: OutlinePass.Bit } ch && !ch.IsQueuedForDeletion()) n++;
                return n;
            }

            int visualOutlines = CountOutlines(visual);
            int weaponOwnOutlines = weaponMeshes.Sum(OwnOutline);
            int mantleOwnOutlines = mantleMeshes.Sum(OwnOutline);
            int carryOutlines = CountOutlines(carryModel);
            int flag400Outlines = CountOutlines(flag400Mi);
            int enchantOutlines = enchantNodes.Sum(CountOutlines);
            int mantleFxOutlines = mantleFxNodes.Sum(CountOutlines);
            int buffOutlines = CountOutlines(fxBone) + CountOutlines(fxDummy) + CountOutlines(sep) + CountOutlines(eo) + CountOutlines(gpuP) + CountOutlines(cpuP);
            int shadowOutlines = CountOutlines(shadow);
            int mountOutlines = mount != null ? CountOutlines(mount.Visual) : 0;
            int placedOutlines = CountOutlines(targetMesh) + CountOutlines(placedRoot.GetNode("PlacedMmi"));
            int placedLeaked = CountOutlines(placedFx) + CountOutlines(placedShadow) + CountOutlines(placedFxMmi);

            if (visualOutlines <= 0) fails.Add("outline effects: player body/equips got no black outline occluder copies");
            if (weaponOwnOutlines != weaponMeshes.Count) fails.Add($"outline effects: weapon own meshes got {weaponOwnOutlines} outline copies, want {weaponMeshes.Count}");
            if (mantleOwnOutlines != mantleMeshes.Count) fails.Add($"outline effects: mantle own meshes got {mantleOwnOutlines} outline copies, want {mantleMeshes.Count}");
            if (carryOutlines != 1) fails.Add($"outline effects: CarriedModel on {Look.CarriedModel.Point} got {carryOutlines} outline copies, want 1");
            if (flag400Outlines != 0) fails.Add($"outline effects: 0x400-flag mesh leaked {flag400Outlines} outline copies");
            if (enchantOutlines != 0) fails.Add($"outline effects: weapon enchant effect planes leaked {enchantOutlines} outline copies (of {enchantMeshes} meshes)");
            if (mantleFxOutlines != 0) fails.Add($"outline effects: mantle idle effect planes leaked {mantleFxOutlines} outline copies (of {mantleFxMeshes} meshes)");
            if (buffOutlines != 0) fails.Add($"outline effects: attached buff/dummy/separate/effectObject/particle nodes leaked {buffOutlines} outline copies");
            if (shadowOutlines != 0) fails.Add($"outline effects: BlobShadow leaked {shadowOutlines} outline copies");
            if (mountOutlines != 0) fails.Add($"outline effects: Mount.Visual leaked {mountOutlines} outline copies under Player = () => pc.Visual");
            if (placedOutlines != 2) fails.Add($"outline effects: placed cube real meshes got {placedOutlines} outline copies, want 2");
            if (placedLeaked != 0) fails.Add($"outline effects: placed cube effect/shadow subtrees leaked {placedLeaked} outline copies");

            // Item 269: gear/visual swap while highlight is active must rebuild player outline via RefreshPlayerOutline
            var swapMesh = new MeshInstance3D { Name = "GearSwapMesh", Mesh = box };
            visual.AddChild(swapMesh);
            testDraws.RefreshPlayerOutline();
            int afterSwap = CountOutlines(visual);
            if (afterSwap != visualOutlines + 1)
                fails.Add($"outline refresh (269): expected {visualOutlines + 1} player outlines after adding mesh and RefreshPlayerOutline, got {afterSwap}");
            visual.RemoveChild(swapMesh);
            swapMesh.Free();
            testDraws.RefreshPlayerOutline();
            int afterRemove = CountOutlines(visual);
            if (afterRemove != visualOutlines)
                fails.Add($"outline refresh (269): expected {visualOutlines} player outlines after removing mesh, got {afterRemove}");

            // also test passing pc directly (covering BlobShadow and Mount loopEffect even if root is Player) and a real mantle swoosh
            testDraws.HighlightPlaced(1, false);
            var swooshVisual = mb.Build(md, "SwooshPc"); AddChild(swooshVisual);
            var swApplier = new EquipApplier(packs, mb);
            swApplier.Apply(swooshVisual, md, 0, new[] { new EquipItem { Id = MantleSwoosh, Uid = MantleSwoosh, Slot = EquipSlot.MT } });
            var swooshes = swooshVisual.FindChildren($"itemfx_{MantleSwoosh}_*", "", true, false).OfType<SwooshEffect>().ToList();
            if (swooshes.Count == 0) fails.Add($"outline effects: mantle {MantleSwoosh} made no SwooshEffect");
            testDraws.Player = () => pc;
            testDraws.HighlightPlaced(1, true);
            if (CountOutlines(shadow) != 0) fails.Add($"outline effects: direct Player root leaked {CountOutlines(shadow)} BlobShadow outline copies");
            if (mount != null && CountOutlines(mount.Visual.GetNodeOrNull("MountLoopFx")) != 0)
                fails.Add("outline effects: direct Player root leaked Mount loop EffectInstance outline copies");
            testDraws.HighlightPlaced(1, false);
            testDraws.Player = () => swooshVisual;
            testDraws.HighlightPlaced(1, true);
            int swooshOutlines = swooshes.Sum(CountOutlines);
            if (swooshOutlines != 0) fails.Add($"outline effects: mantle SwooshEffect leaked {swooshOutlines} outline copies");

            // steady-state UpdateOutline path allocates 0 bytes when nothing changes
            testDraws.HighlightPlaced(1, false);
            testDraws.HighlightPlaced(999, false);
            long alloc0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10; i++) testDraws.HighlightPlaced(999, false);
            long alloc = GC.GetAllocatedBytesForCurrentThread() - alloc0;
            if (alloc != 0) fails.Add($"outline effects: idle UpdateOutline path allocated {alloc} B over 10 calls");

            GD.Print($"interact draws check: outline skips effects (weapon {weaponId} own {weaponOwnOutlines}/{weaponMeshes.Count} enchant {enchantMeshes}, mantle {MantleNif} own {mantleOwnOutlines}/{mantleMeshes.Count} fx {mantleFxMeshes}, carry {carryOutlines}, flag400 {flag400Outlines}, swooshes {swooshes.Count}, player outlines {visualOutlines}, leaked 0, idle alloc {alloc} B)");
            swooshVisual.QueueFree();
            placedRoot.QueueFree();
            pc.QueueFree();
        }
        finally { EquipApplier.EnchantEffectShown = prevEnchantShown; }
        if (!ReferenceEquals(EquipApplier.EnchantEffectShown, prevEnchantShown))
            fails.Add("outline effects: EquipApplier.EnchantEffectShown was not restored");
    }

    /// <summary>
    /// A spawned MS2InteractMesh's draws, built as a placed cube's are: every InstallBillBoard item's model (every row of the item table
    /// is read; the data holds 12, 20600001-20600012) draws each colour mesh with the spawned entity's material colour in COLOR (alpha 0: the NIF
    /// material's own ambient and diffuse, FieldBuilder.ColorOf), not Godot's white default; a shimmer model (the cave haze
    /// eff_ca_shimmer_01) draws no colour mesh (ms2renderlistprocessor.cpp:198, :693) but one shimmer layer draw per shimmer
    /// mesh, no shadow, watched for ShimmerPass.
    /// </summary>
    void CheckSpawnedMeshDraws()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var items = GameTables.Shared(packs, GameOptions.StringLanguage).Items;
        var root = new Node3D { Name = "SpawnedMeshDrawsRoot" };
        AddChild(root);
        var sDraws = new FieldInteractDraws(new Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>>(), null) { OutlineParent = root };
        AddChild(sDraws.Fader);
        var sLive = new LiveInteractObjects(new Host { Draws = sDraws }, InteractObjectTable.Shared(packs));
        sLive.Attach(Array.Empty<FieldEntity>());
        sDraws.SpawnWith(fnpcs, root, fb);
        sDraws.Bind(sLive, null);

        int at = 0;
        Node3D Spawn(string a, string b)
        {
            string name = "EventCreate_SpawnDraws" + at;
            sLive.Apply(new InteractObjectMessage
            {
                Mode = InteractObjectMessage.ModeAdd, Name = name, State = 0, Kind = InteractObjectMessage.KindMesh, RowId = 11000004,
                Position = new System.Numerics.Vector3(400 * at++, 0, 0), Rotation = System.Numerics.Vector3.Zero,
                Model = "MS2InteractMesh", AssetA = a, AssetB = b, Scale = 1,
            });
            return root.GetNodeOrNull<Node3D>(name + "_A");
        }
        static bool Colored(MeshInstance3D mi)
        {
            if (mi.Mesh is not ArrayMesh am) return false;
            var c = am.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Color];
            if (c.VariantType == Variant.Type.Nil) return false;
            foreach (var x in c.AsColorArray()) if (x != new Color(0, 0, 0, 0)) return false;
            return true;
        }
        static (int Color, int Shimmer, int Watched, int Bad) Draws(Node3D n)
        {
            int color = 0, shimmer = 0, watched = 0, bad = 0;
            foreach (var c in n.GetChildren())
            {
                if (c is MeshInstance3D mi && mi.Layers != GlowPass.Bit) { color++; if (!Colored(mi)) bad++; }
                if (c is MultiMeshInstance3D sh && sh.Layers == Field.ShimmerLayer)
                {
                    shimmer++;
                    if (sh.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off) bad++;
                    if (sh.GetNodeOrNull<ShimmerWatch>("ShimmerWatch") != null) watched++;
                }
            }
            return (color, shimmer, watched, bad);
        }

        // the whole item table: every item that installs a billboard (FunctionName InstallBillBoard), wherever its id lies
        int billboards = 0, meshItems = 0, meshes = 0, shimmerMeshes = 0, scanned = 0;
        foreach (int id in items.Ids())
        {
            scanned++;
            if (items.Get(id) is not { FunctionName: "InstallBillBoard" } d) continue;
            billboards++;
            if (d.FunctionXmlString("model") != "MS2InteractMesh") continue;
            meshItems++;
            string stem = d.FunctionXmlString("normal");
            var me = fb.ScenegraphModel("urn:gamebryo-scenegraph:" + stem);
            var node = Spawn(stem, d.FunctionXmlString("reactable"));
            if (me == null || node == null) { fails.Add($"spawned mesh draws: item {id} model {stem} not spawned"); continue; }
            int own = me.Meshes.Count(x => !x.mesh.Shimmer), shim = me.Meshes.Count - own;
            meshes += me.Meshes.Count;
            shimmerMeshes += shim;
            var (color, shimmer, watched, bad) = Draws(node);
            if (color != own || shimmer != shim || watched != shim || bad != 0)
                fails.Add($"spawned mesh draws: item {id} {stem}: {color}/{own} colour draws, {shimmer}/{shim} shimmer draws ({watched} watched), {bad} without the entity colour or casting");
        }
        if (scanned < 1000)
            fails.Add($"spawned mesh draws: the item table gave {scanned} rows, want the whole table");
        if (billboards != 12 || meshItems != 10)
            fails.Add($"spawned mesh draws: {billboards} billboard items ({meshItems} MS2InteractMesh), want 12 (10)");

        const string Haze = "eff_ca_shimmer_01";
        var hm = fb.ScenegraphModel("urn:gamebryo-scenegraph:" + Haze);
        var hn = Spawn(Haze, Haze);
        int hazeShim = hm?.Meshes.Count(x => x.mesh.Shimmer) ?? 0;
        if (hm == null || hn == null || hazeShim == 0) fails.Add($"spawned mesh draws: {Haze} not spawned or without a shimmer mesh");
        else
        {
            var (color, shimmer, watched, bad) = Draws(hn);
            if (color != hm.Meshes.Count - hazeShim || shimmer != hazeShim || watched != hazeShim || bad != 0)
                fails.Add($"spawned mesh draws: {Haze}: {color} colour draws, {shimmer}/{hazeShim} shimmer draws ({watched} watched), {bad} wrong");
        }
        GD.Print($"interact draws check: {billboards} billboard items of {scanned}, {meshItems} MS2InteractMesh with {meshes} meshes ({shimmerMeshes} shimmer) drawn with the entity colour; {Haze} {hazeShim} shimmer meshes on the shimmer layer");
        root.QueueFree();
    }

    /// <summary>
    /// Spawned MS2InteractMesh asset/visibility swaps while highlighted (CInteractObject::SetVisible @0x1413fdca0,
    /// interactobject.cpp:485-494 -> SetEntityHighlight, called on every InteractAction::vfunc_1 poll at
    /// actionkeyobject.cpp:1470), plus sweep of FieldProps interact meshes and placed/spawned interact actors.
    /// </summary>
    void CheckSpawnedMeshAndSwapOutline()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var assets = AssetIndex.For(packs);
        // find two distinct scenegraph NIF stems from the loaded field's interact meshes (AssetA / AssetB, present on both KMS2 and GMS2)
        var stems = new List<string>();
        foreach (var o in live.All.Where(o => o.AssetType == 1))
        {
            foreach (var asset in new[] { o.AssetA, o.AssetB })
            {
                if (string.IsNullOrEmpty(asset)) continue;
                var (_, entry) = assets.Resolve(asset);
                if (string.IsNullOrEmpty(entry)) continue;
                string stem = System.IO.Path.GetFileNameWithoutExtension(entry);
                if (fb.ScenegraphModel("urn:gamebryo-scenegraph:" + stem) != null && !stems.Contains(stem, StringComparer.OrdinalIgnoreCase))
                {
                    stems.Add(stem);
                    if (stems.Count == 2) break;
                }
            }
            if (stems.Count == 2) break;
        }
        if (stems.Count < 2) { fails.Add($"spawned mesh outline: found only {stems.Count} scenegraph stems"); return; }

        var cam = new Camera3D();
        AddChild(cam);
        var spawnRoot = new Node3D { Name = "SpawnedMeshOutlineRoot" };
        AddChild(spawnRoot);
        var sDraws = new FieldInteractDraws(new Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>>(), null)
        {
            OutlineParent = spawnRoot,
            Outline = OutlinePass.Attach(this, cam),
        };
        AddChild(sDraws.Fader);
        var sLive = new LiveInteractObjects(new Host { Draws = sDraws }, InteractObjectTable.Shared(packs));
        sLive.Attach(Array.Empty<FieldEntity>());
        sDraws.SpawnWith(fnpcs, spawnRoot, fb);
        sDraws.Bind(sLive, null);

        const string Name = "EventCreate_SpawnMeshOutline";
        string assetA = "urn:gamebryo-scenegraph:" + stems[0];
        string assetB = "urn:gamebryo-scenegraph:" + stems[1];
        sLive.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeAdd, Name = Name, State = 0, Kind = InteractObjectMessage.KindMesh, RowId = 11000004,
            Position = new System.Numerics.Vector3(0, 0, 0), Rotation = System.Numerics.Vector3.Zero,
            Model = "MS2InteractMesh", AssetA = stems[0], AssetB = stems[1], Scale = 1,
        });
        var spawned = sLive.ByName(Name);
        var nodeA = spawnRoot.GetNodeOrNull<Node3D>(Name + "_A");
        var nodeB = spawnRoot.GetNodeOrNull<Node3D>(Name + "_B");
        if (spawned == null || nodeA == null || nodeB == null)
        {
            fails.Add($"spawned mesh outline: failed to spawn NodeA/NodeB ({stems[0]}, {stems[1]})");
            spawnRoot.QueueFree();
            return;
        }
        void SetS(byte st) => sLive.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = Name, State = st, Kind = InteractObjectMessage.KindMesh });

        sDraws.Highlight(spawned, true);
        int outA0 = CountOutlines(nodeA), outB0 = CountOutlines(nodeB);
        if (outA0 <= 0 || outB0 != 0 || sDraws.OutlineCopies != outA0 || !sDraws.Outline.Active)
            fails.Add($"spawned mesh outline state 0: NodeA={outA0}, NodeB={outB0}, total={sDraws.OutlineCopies}, active={sDraws.Outline.Active}");

        // state 0 -> 1 while highlighted: NodeA hides, NodeB shows -> outline must move to NodeB
        SetS(1);
        int outA1 = CountOutlines(nodeA), outB1 = CountOutlines(nodeB);
        if (outA1 != 0 || outB1 <= 0 || sDraws.OutlineCopies != outB1 || !sDraws.Outline.Active)
            fails.Add($"spawned mesh outline state 1 (swap A->B): NodeA={outA1}, NodeB={outB1}, total={sDraws.OutlineCopies}, active={sDraws.Outline.Active}");

        // state 1 -> 2 while highlighted: both hidden -> outline copies must clear and pass go idle
        SetS(2);
        int outA2 = CountOutlines(nodeA), outB2 = CountOutlines(nodeB);
        if (outA2 != 0 || outB2 != 0 || sDraws.OutlineCopies != 0 || sDraws.Outline.Active)
            fails.Add($"spawned mesh outline state 2 (hidden): NodeA={outA2}, NodeB={outB2}, total={sDraws.OutlineCopies}, active={sDraws.Outline.Active}");

        // state 2 -> 0 while highlighted: NodeA shows again -> outline must return to NodeA
        SetS(0);
        int outA3 = CountOutlines(nodeA), outB3 = CountOutlines(nodeB);
        if (outA3 <= 0 || outB3 != 0 || sDraws.OutlineCopies != outA3 || !sDraws.Outline.Active)
            fails.Add($"spawned mesh outline state 0 (from 2): NodeA={outA3}, NodeB={outB3}, total={sDraws.OutlineCopies}, active={sDraws.Outline.Active}");

        // ReactObjectAni swap while highlighted
        sDraws.ReactObjectAni(spawned, assetB);
        if (CountOutlines(nodeA) != 0 || CountOutlines(nodeB) <= 0)
            fails.Add($"spawned mesh outline ReactObjectAni->B: NodeA={CountOutlines(nodeA)}, NodeB={CountOutlines(nodeB)}");
        sDraws.ReactObjectAni(spawned, assetA);
        if (CountOutlines(nodeA) <= 0 || CountOutlines(nodeB) != 0)
            fails.Add($"spawned mesh outline ReactObjectAni->A: NodeA={CountOutlines(nodeA)}, NodeB={CountOutlines(nodeB)}");
        sDraws.Highlight(spawned, false);

        // ownless spawned mesh (unresolved AssetA, valid AssetB): state 0 -> 1 -> 0 while highlighted
        const string OwnlessName = "EventCreate_SpawnOwnless";
        sLive.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeAdd, Name = OwnlessName, State = 0, Kind = InteractObjectMessage.KindMesh, RowId = 11000004,
            Position = new System.Numerics.Vector3(300, 0, 0), Rotation = System.Numerics.Vector3.Zero,
            Model = "MS2InteractMesh", AssetA = "no_such_nif_asset_a", AssetB = stems[1], Scale = 1,
        });
        var ownless = sLive.ByName(OwnlessName);
        var ownlessB = spawnRoot.GetNodeOrNull<Node3D>(OwnlessName + "_B");
        sDraws.Highlight(ownless, true);
        if (sDraws.OutlineCopies != 0 || sDraws.Outline.Active)
            fails.Add($"ownless spawned mesh state 0: copies={sDraws.OutlineCopies}, active={sDraws.Outline.Active}");
        sLive.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = OwnlessName, State = 1, Kind = InteractObjectMessage.KindMesh });
        if (CountOutlines(ownlessB) <= 0 || !sDraws.Outline.Active)
            fails.Add($"ownless spawned mesh state 1: NodeB={CountOutlines(ownlessB)}, active={sDraws.Outline.Active}");
        sDraws.Highlight(ownless, false);
        sDraws.Detach();

        // Item 268 + M1: field-placed MS2InteractMesh PlayReactAni naming a 3rd asset URN (neither AssetA nor AssetB)
        var thirdHost = new Host();
        var thirdRoot = new Node3D { Name = "ReactAniThirdRoot" };
        AddChild(thirdRoot);
        var thirdDraws = new FieldInteractDraws(fb.InteractMeshDraws, null)
        {
            OutlineParent = thirdRoot,
            Outline = OutlinePass.Attach(this, cam),
        };
        AddChild(thirdDraws.Fader);
        thirdHost.Draws = thirdDraws;
        var thirdLive = new LiveInteractObjects(thirdHost, InteractObjectTable.Shared(packs));
        thirdLive.Attach(live.All.Where(x => x.Entity != null).Select(x => x.Entity).ToList());
        thirdDraws.SpawnWith(fnpcs, thirdRoot, fb);
        thirdDraws.Bind(thirdLive, null);
        var targetMesh = thirdLive.All.FirstOrDefault(x => x.Entity != null && x.AssetType == 1);
        if (targetMesh == null)
        {
            fails.Add("reactAni 3rd asset (268): no field-placed MS2InteractMesh on test field");
        }
        else
        {
            thirdLive.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = targetMesh.Name, State = 0, Kind = targetMesh.Kind });
            string thirdUrn = "urn:gamebryo-scenegraph:" + stems[0];
            thirdDraws.ReactObjectAni(targetMesh, thirdUrn);
            var reactNode = thirdRoot.GetNodeOrNull<Node3D>(targetMesh.Name + "_React");
            if (reactNode == null || !reactNode.Visible)
                fails.Add($"reactAni 3rd asset (268): expected visible {targetMesh.Name}_React node for {thirdUrn}");
            thirdDraws.Highlight(targetMesh, true);
            if (reactNode != null && CountOutlines(reactNode) <= 0)
                fails.Add("reactAni 3rd asset (268): highlighted 3rd-asset mesh got 0 outline copies");
            thirdLive.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = targetMesh.Name, State = 0, Kind = targetMesh.Kind });
            if (reactNode != null && reactNode.Visible)
                fails.Add("reactAni 3rd asset (268): 3rd-asset node stayed visible after state reset");
            thirdDraws.ReactObjectAni(targetMesh, thirdUrn);
            thirdDraws.Detach();
            if (reactNode != null && GodotObject.IsInstanceValid(reactNode) && !reactNode.IsQueuedForDeletion())
                fails.Add("reactAni 3rd asset (268/M1): Detach() leaked 3rd-asset reactAniMesh node");
        }
        thirdRoot.QueueFree();

        // sweep 2: FieldProps interact mesh swap while highlighted (02000332_bf has ownProps; 02000312_bf has reactable twins)
        foreach (var (px, wantOwn, wantTwin) in new[] { ("02000332_bf", true, false), ("02000312_bf", false, true) })
        {
            var bp = BuildField(px);
            bp.Draws.OutlineParent = bp.Fb.Visuals;
            bp.Draws.Outline = OutlinePass.Attach(this, cam);
            var propObj = bp.Live.All.FirstOrDefault(o => o.AssetType == 1 && (wantOwn ? bp.Fb.DrawnElsewhere.Contains(o.Entity) : bp.Draws.ReactableProp(o.Entity) != null));
            if (propObj == null) { fails.Add($"FieldProps outline ({px}): no target object found"); continue; }
            var ownNode = bp.Fb.DrawnElsewhere.Contains(propObj.Entity) ? bp.Props.NodeOf(propObj.Entity) : null;
            var twinNode = bp.Draws.ReactableProp(propObj.Entity) is { } tw ? bp.Props.NodeOf(tw) : null;
            bp.Draws.Highlight(propObj, true);
            if (ownNode != null && CountOutlines(ownNode) <= 0)
                fails.Add($"FieldProps outline ({px}) state 0: own={CountOutlines(ownNode)}, want >0");
            if (twinNode != null && CountOutlines(twinNode) != 0)
                fails.Add($"FieldProps outline ({px}) state 0: hidden twin leaked {CountOutlines(twinNode)} outline copies");
            bp.State(propObj, 1);
            if (ownNode != null && CountOutlines(ownNode) != 0)
                fails.Add($"FieldProps outline ({px}) state 1: hidden own leaked {CountOutlines(ownNode)} outline copies");
            if (twinNode != null && CountOutlines(twinNode) <= 0)
                fails.Add($"FieldProps outline ({px}) state 1: twin={CountOutlines(twinNode)}, want >0");
            bp.State(propObj, 2);
            if (bp.Draws.OutlineCopies != 0 || bp.Draws.Outline.Active)
                fails.Add($"FieldProps outline ({px}) state 2 (hidden): copies={bp.Draws.OutlineCopies}, active={bp.Draws.Outline.Active}");
            bp.State(propObj, 0);
            if (ownNode != null && CountOutlines(ownNode) <= 0)
                fails.Add($"FieldProps outline ({px}) state 0 (restored): own={CountOutlines(ownNode)}, want >0");
            if (twinNode != null && CountOutlines(twinNode) != 0)
                fails.Add($"FieldProps outline ({px}) state 0 (restored): hidden twin leaked {CountOutlines(twinNode)} outline copies");
            bp.Draws.Highlight(propObj, false);
        }

        // sweep 3: spawned interact actor visibility swap while highlighted (state 1 -> 2 -> 0)
        const string ActorName = "EventCreate_ActorOutline";
        sLive.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeAdd, Name = ActorName, State = 1, Kind = InteractObjectMessage.KindMesh, RowId = 11000004,
            Position = new System.Numerics.Vector3(600, 0, 0), Rotation = System.Numerics.Vector3.Zero,
            Model = "MS2InteractActor", Anim = "interaction_chestA_01", AssetA = "Opened_A", AssetB = "Idle_A", Scale = 1,
        });
        var actObj = sLive.ByName(ActorName);
        var actNode = sDraws.Actor(actObj)?.Root;
        if (actObj != null && actNode != null)
        {
            sDraws.Highlight(actObj, true);
            if (CountOutlines(actNode) <= 0 || !sDraws.Outline.Active)
                fails.Add($"actor outline state 1: copies={CountOutlines(actNode)}, active={sDraws.Outline.Active}");
            sLive.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = ActorName, State = 2, Kind = InteractObjectMessage.KindMesh });
            if (CountOutlines(actNode) != 0 || sDraws.OutlineCopies != 0 || sDraws.Outline.Active)
                fails.Add($"actor outline state 2 (hidden): copies={CountOutlines(actNode)}, total={sDraws.OutlineCopies}, active={sDraws.Outline.Active}");
            sLive.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = ActorName, State = 0, Kind = InteractObjectMessage.KindMesh });
            if (CountOutlines(actNode) <= 0 || !sDraws.Outline.Active)
                fails.Add($"actor outline state 0 (shown): copies={CountOutlines(actNode)}, active={sDraws.Outline.Active}");

            // freed actor root: Highlight, SetVisible (via state toggle), and Drawn must not throw ObjectDisposedException
            actNode.Free();
            sDraws.Highlight(actObj, true);
            if (sDraws.OutlineCopies != 0 || sDraws.Outline.Active)
                fails.Add($"freed actor outline Highlight: copies={sDraws.OutlineCopies}, active={sDraws.Outline.Active}");
            sLive.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = ActorName, State = 2, Kind = InteractObjectMessage.KindMesh });
            sLive.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = ActorName, State = 1, Kind = InteractObjectMessage.KindMesh });
            sLive.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = ActorName, State = 0, Kind = InteractObjectMessage.KindMesh });
            if (sDraws.Drawn(actObj) != false)
                fails.Add($"freed actor Drawn: {sDraws.Drawn(actObj)}, want false");
            sDraws.Highlight(actObj, false);
        }

        GD.Print($"interact draws check: spawned mesh ({stems[0]} <-> {stems[1]}), FieldProps and actor swap outlines verified");
        sDraws.Detach();
        spawnRoot.QueueFree();
    }

    /// <summary>
    /// Item 269 (MS2ForceColorMaterial, ms2forcecolormaterial.cpp:20-41, @0x142776f60): surfaces with alpha test,
    /// morph targets or billboard facing get per-surface <c>outline_mask.gdshader</c> copies carrying their
    /// parameters and force_color (green for targets, black for the local player), while plain opaque static
    /// surfaces share the flat unshaded material.
    /// </summary>
    void CheckOutlineMaskShader()
    {
        var cam = new Camera3D();
        AddChild(cam);
        var root = new Node3D { Name = "OutlineMaskRoot" };
        AddChild(root);
        var playerRoot = new Node3D { Name = "OutlineMaskPlayer" };
        AddChild(playerRoot);

        var fieldShader = GD.Load<Shader>("res://shaders/field_lit.gdshader");
        var dummyTex = ImageTexture.CreateFromImage(Image.CreateEmpty(2, 2, false, Image.Format.Rgba8));

        var opaqueMat = new ShaderMaterial { Shader = fieldShader };
        opaqueMat.SetShaderParameter(ShaderParam.AlphaTest, false);

        var alphaMat = new ShaderMaterial { Shader = fieldShader };
        alphaMat.SetShaderParameter(ShaderParam.AlphaTest, true);
        alphaMat.SetShaderParameter(ShaderParam.AlphaRef, 0.42f);
        alphaMat.SetShaderParameter(ShaderParam.AlphaClip, new Vector3(0f, 1f, 0f));
        alphaMat.SetShaderParameter(ShaderParam.MatAlpha, 0.85f);
        alphaMat.SetShaderParameter(ShaderParam.HasTex, true);
        alphaMat.SetShaderParameter(ShaderParam.BaseTex, dummyTex);

        var morphMat = new ShaderMaterial { Shader = fieldShader };
        morphMat.SetShaderParameter(ShaderParam.MorphCount, 2);
        morphMat.SetShaderParameter(ShaderParam.MorphClamp, true);
        morphMat.SetShaderParameter(ShaderParam.MorphStatic, new Vector3(0.5f, 0.25f, 0f));

        var bbMat = new ShaderMaterial { Shader = fieldShader };
        bbMat.SetShaderParameter(ShaderParam.BbMode, 1);

        // field_lit (has_vcolor + vcolor_amb_diff -> vc_source 1) and character_lit (vc_opacity -> vc_source 2)
        var fieldVcMat = new ShaderMaterial { Shader = fieldShader };
        fieldVcMat.SetShaderParameter(ShaderParam.AlphaTest, true);
        fieldVcMat.SetShaderParameter(ShaderParam.HasVcolor, true);
        fieldVcMat.SetShaderParameter(ShaderParam.VcolorAmbDiff, true);

        var charBaseMat = (ShaderMaterial)builder.CharacterMaterial(new ModelMesh { MaterialAlpha = 1f });
        var charVcMat = new ShaderMaterial { Shader = charBaseMat.Shader };
        charVcMat.SetShaderParameter(ShaderParam.AlphaTest, true);
        charVcMat.SetShaderParameter(ShaderParam.VcOpacity, true);

        // BAKED_SKIN mesh owned by a BakedPlayer with non-zero CustomAabb
        var bakedShader = ModelBuilder.BakedForm(charBaseMat.Shader);
        var bakedMat = new ShaderMaterial { Shader = bakedShader };
        bakedMat.SetShaderParameter(ShaderParam.BakeTex, dummyTex);
        bakedMat.SetShaderParameter(ShaderParam.BakeLo, new Vector4(-10f, -10f, -10f, 0f));
        bakedMat.SetShaderParameter(ShaderParam.BakeSpan, new Vector4(20f, 20f, 20f, 1f));
        bakedMat.SetShaderParameter(ShaderParam.BakeWidth, 64);
        bakedMat.SetShaderParameter(ShaderParam.BakeBlockRows, 16);

        var plainBox = new BoxMesh();
        plainBox.SurfaceSetMaterial(0, opaqueMat);
        var plainMi = new MeshInstance3D { Name = "PlainMesh", Mesh = plainBox };
        root.AddChild(plainMi);

        // mixed 2-surface mesh: surface 0 plain opaque, surface 1 alpha-tested
        var mixed = new ArrayMesh();
        var boxArrays = plainBox.SurfaceGetArrays(0);
        mixed.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, boxArrays);
        mixed.SurfaceSetMaterial(0, opaqueMat);
        mixed.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, boxArrays);
        mixed.SurfaceSetMaterial(1, alphaMat);
        var mixedMi = new MeshInstance3D { Name = "MixedMesh", Mesh = mixed };
        root.AddChild(mixedMi);

        var morphBox = new BoxMesh();
        morphBox.SurfaceSetMaterial(0, morphMat);
        var morphMi = new MeshInstance3D { Name = "MorphMesh", Mesh = morphBox };
        root.AddChild(morphMi);

        var bbBox = new BoxMesh();
        bbBox.SurfaceSetMaterial(0, bbMat);
        var bbMm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = bbBox, InstanceCount = 1 };
        InstanceRows.SetTransform(bbMm, 0, Transform3D.Identity);
        var bbMmi = new MultiMeshInstance3D { Name = "BillboardMmi", Multimesh = bbMm };
        root.AddChild(bbMmi);

        var cubeBox = new BoxMesh();
        cubeBox.SurfaceSetMaterial(0, alphaMat);
        var cubeMm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = cubeBox, InstanceCount = 1 };
        InstanceRows.SetTransform(cubeMm, 0, Transform3D.Identity);

        var playerBox = new BoxMesh();
        playerBox.SurfaceSetMaterial(0, alphaMat);
        var playerMi = new MeshInstance3D { Name = "PlayerAlphaMesh", Mesh = playerBox };
        playerRoot.AddChild(playerMi);

        var fieldVcBox = new BoxMesh();
        fieldVcBox.SurfaceSetMaterial(0, fieldVcMat);
        var fieldVcMi = new MeshInstance3D { Name = "FieldVcAlphaMesh", Mesh = fieldVcBox };
        root.AddChild(fieldVcMi);

        var charVcBox = new BoxMesh();
        charVcBox.SurfaceSetMaterial(0, charVcMat);
        var charVcMi = new MeshInstance3D { Name = "CharVcAlphaMesh", Mesh = charVcBox };
        root.AddChild(charVcMi);

        var bakedBox = new BoxMesh();
        bakedBox.SurfaceSetMaterial(0, bakedMat);
        var bakedAabb = new Aabb(new Vector3(-5f, -2f, -3f), new Vector3(10f, 12f, 8f));
        var bakedMi = new MeshInstance3D { Name = "BakedSkinMesh", Mesh = bakedBox, CustomAabb = bakedAabb };
        root.AddChild(bakedMi);
        var bakedPlayer = new BakedPlayer(null, new[] { bakedMi.GetInstance() });
        BakedPlayer.Owners.AddOrUpdate(bakedMi, bakedPlayer);

        var cubeParent = new Node3D { Name = "OutlineMaskCubeParent" };
        AddChild(cubeParent);

        var maskDraws = new FieldInteractDraws(new Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>>(), null)
        {
            OutlineParent = cubeParent,
            Outline = OutlinePass.Attach(this, cam),
            Player = () => playerRoot,
            PlacedNode = k => k == 1 ? root : null,
            CubeDraws = k => k == 2 ? new[] { (cubeMm, 0, Transform3D.Identity) } : null,
        };
        AddChild(maskDraws.Fader);
        maskDraws.HighlightPlaced(1, true);
        maskDraws.HighlightCube(2, true);

        static MeshInstance3D FirstOutlineChild(Node parent)
        {
            for (int i = 0, c = parent.GetChildCount(); i < c; i++)
                if (parent.GetChild(i) is MeshInstance3D { Layers: OutlinePass.Bit } ch && !ch.IsQueuedForDeletion()) return ch;
            return null;
        }

        // 1. Plain opaque surface reuses flat shared StandardMaterial3D
        var plainCopy = FirstOutlineChild(plainMi);
        if (plainCopy == null) fails.Add("outline mask (269): plain mesh got no outline copy");
        else if (plainCopy.MaterialOverride is not StandardMaterial3D)
            fails.Add($"outline mask (269): plain opaque mesh did not reuse flat StandardMaterial3D (got {plainCopy.MaterialOverride?.GetType().Name ?? "null"})");

        // 2. Mixed 2-surface mesh: surface 0 shares flat StandardMaterial3D, surface 1 uses outline_mask.gdshader with alpha_test + base_tex
        var mixedCopy = FirstOutlineChild(mixedMi);
        if (mixedCopy == null) fails.Add("outline mask (269): mixed mesh got no outline copy");
        else
        {
            if (mixedCopy.MaterialOverride != null)
                fails.Add("outline mask (269): mixed alpha-test mesh kept blanket MaterialOverride instead of per-surface materials");
            var s0 = mixedCopy.GetSurfaceOverrideMaterial(0);
            if (plainCopy != null && !ReferenceEquals(s0, plainCopy.MaterialOverride))
                fails.Add($"outline mask (269): opaque surface 0 did not share flat material (got {s0?.GetType().Name ?? "null"})");
            if (mixedCopy.GetSurfaceOverrideMaterial(1) is not ShaderMaterial sm1
                || sm1.Shader == null || !sm1.Shader.ResourcePath.EndsWith("outline_mask.gdshader", StringComparison.Ordinal))
                fails.Add($"outline mask (269): alpha-tested surface 1 did not get outline_mask.gdshader (got {mixedCopy.GetSurfaceOverrideMaterial(1)?.GetType().Name ?? "null"})");
            else
            {
                using var at = sm1.GetShaderParameter(ShaderParam.AlphaTest);
                using var ar = sm1.GetShaderParameter(ShaderParam.AlphaRef);
                using var ht = sm1.GetShaderParameter(ShaderParam.HasTex);
                using var bt = sm1.GetShaderParameter(ShaderParam.BaseTex);
                using var ma = sm1.GetShaderParameter(ShaderParam.MatAlpha);
                using var fc = sm1.GetShaderParameter(ShaderParam.ForceColor);
                if (!at.AsBool() || Mathf.Abs(ar.AsSingle() - 0.42f) > 1e-4f || !ht.AsBool()
                    || !ReferenceEquals(bt.AsGodotObject(), dummyTex) || Mathf.Abs(ma.AsSingle() - 0.85f) > 1e-4f
                    || fc.AsVector3().DistanceTo(new Vector3(0f, 1f, 0f)) > 1e-4f)
                    fails.Add($"outline mask (269): alpha-tested surface 1 params mismatch (alpha_test={at}, ref={ar}, has_tex={ht}, mat_alpha={ma}, force_color={fc})");
            }
        }

        // 3. Morph mesh uses outline_mask.gdshader carrying morph_count/morph_clamp/morph_static
        var morphCopy = FirstOutlineChild(morphMi);
        if (morphCopy?.GetSurfaceOverrideMaterial(0) is not ShaderMaterial smMorph
            || smMorph.Shader == null || !smMorph.Shader.ResourcePath.EndsWith("outline_mask.gdshader", StringComparison.Ordinal))
            fails.Add("outline mask (269): morph mesh did not get outline_mask.gdshader");
        else
        {
            using var mc = smMorph.GetShaderParameter(ShaderParam.MorphCount);
            using var mcl = smMorph.GetShaderParameter(ShaderParam.MorphClamp);
            using var ms = smMorph.GetShaderParameter(ShaderParam.MorphStatic);
            if (mc.AsInt32() != 2 || !mcl.AsBool() || ms.AsVector3().DistanceTo(new Vector3(0.5f, 0.25f, 0f)) > 1e-4f)
                fails.Add($"outline mask (269): morph params mismatch (count={mc}, clamp={mcl}, static={ms})");
        }

        // 4. Billboard MultiMeshInstance3D uses outline_mask.gdshader carrying bb_mode
        var bbCopy = FirstOutlineChild(bbMmi);
        if (bbCopy?.GetSurfaceOverrideMaterial(0) is not ShaderMaterial smBb
            || smBb.Shader == null || !smBb.Shader.ResourcePath.EndsWith("outline_mask.gdshader", StringComparison.Ordinal))
            fails.Add("outline mask (269): billboard MultiMeshInstance3D did not get outline_mask.gdshader");
        else
        {
            using var bm = smBb.GetShaderParameter(ShaderParam.BbMode);
            if (bm.AsInt32() != 1) fails.Add($"outline mask (269): billboard bb_mode={bm}, want 1");
        }

        // 5. InstanceOutline MultiMesh path carries alpha_test + base_tex
        var cubeCopy = FirstOutlineChild(cubeParent);
        if (cubeCopy?.GetSurfaceOverrideMaterial(0) is not ShaderMaterial smCube
            || smCube.Shader == null || !smCube.Shader.ResourcePath.EndsWith("outline_mask.gdshader", StringComparison.Ordinal))
            fails.Add("outline mask (269): InstanceOutline alpha-tested MultiMesh did not get outline_mask.gdshader");
        else
        {
            using var at = smCube.GetShaderParameter(ShaderParam.AlphaTest);
            using var bt = smCube.GetShaderParameter(ShaderParam.BaseTex);
            if (!at.AsBool() || !ReferenceEquals(bt.AsGodotObject(), dummyTex))
                fails.Add($"outline mask (269): InstanceOutline alpha-test params mismatch (alpha_test={at})");
        }

        // 6. Local player alpha-tested mesh gets black force_color (0, 0, 0)
        var playerCopy = FirstOutlineChild(playerMi);
        if (playerCopy?.GetSurfaceOverrideMaterial(0) is not ShaderMaterial smPlayer
            || smPlayer.Shader == null || !smPlayer.Shader.ResourcePath.EndsWith("outline_mask.gdshader", StringComparison.Ordinal))
            fails.Add("outline mask (269): local player alpha-tested mesh did not get outline_mask.gdshader");
        else
        {
            using var at = smPlayer.GetShaderParameter(ShaderParam.AlphaTest);
            using var fc = smPlayer.GetShaderParameter(ShaderParam.ForceColor);
            if (!at.AsBool() || fc.AsVector3().DistanceTo(Vector3.Zero) > 1e-4f)
                fails.Add($"outline mask (269): local player mask params mismatch (alpha_test={at}, force_color={fc})");
        }

        // 7. Vertex-alpha opacity derives vc_source = 1 for field_lit and vc_source = 2 for character_lit
        var fieldVcCopy = FirstOutlineChild(fieldVcMi);
        if (fieldVcCopy?.GetSurfaceOverrideMaterial(0) is not ShaderMaterial smFieldVc
            || smFieldVc.Shader == null || !smFieldVc.Shader.ResourcePath.EndsWith("outline_mask.gdshader", StringComparison.Ordinal))
            fails.Add("outline mask (269): field_lit vertex-alpha mesh did not get outline_mask.gdshader");
        else
        {
            using var vs = smFieldVc.GetShaderParameter(ShaderParam.VcSource);
            using var vo = smFieldVc.GetShaderParameter(ShaderParam.VcOpacity);
            if (vs.AsInt32() != 1 || !vo.AsBool())
                fails.Add($"outline mask (269): field_lit vertex-alpha expected vc_source=1, vc_opacity=true, got vc_source={vs}, vc_opacity={vo}");
        }

        var charVcCopy = FirstOutlineChild(charVcMi);
        if (charVcCopy?.GetSurfaceOverrideMaterial(0) is not ShaderMaterial smCharVc
            || smCharVc.Shader == null || !smCharVc.Shader.ResourcePath.EndsWith("outline_mask.gdshader", StringComparison.Ordinal))
            fails.Add("outline mask (269): character_lit vertex-alpha mesh did not get outline_mask.gdshader");
        else
        {
            using var vs = smCharVc.GetShaderParameter(ShaderParam.VcSource);
            using var vo = smCharVc.GetShaderParameter(ShaderParam.VcOpacity);
            if (vs.AsInt32() != 2 || !vo.AsBool())
                fails.Add($"outline mask (269): character_lit vertex-alpha expected vc_source=2, vc_opacity=true, got vc_source={vs}, vc_opacity={vo}");
        }

        // 8. BAKED_SKIN outline copy gets BAKED_SKIN shader form with bake_tex, CustomAabb, and BakedPlayer twin registration
        var bakedCopy = FirstOutlineChild(bakedMi);
        if (bakedCopy == null) fails.Add("outline mask (269): BAKED_SKIN mesh got no outline copy");
        else
        {
            if (bakedCopy.CustomAabb.Position.DistanceTo(bakedAabb.Position) > 1e-4f
                || bakedCopy.CustomAabb.Size.DistanceTo(bakedAabb.Size) > 1e-4f)
                fails.Add($"outline mask (269): BAKED_SKIN copy CustomAabb={bakedCopy.CustomAabb}, want {bakedAabb}");
            if (bakedCopy.GetSurfaceOverrideMaterial(0) is not ShaderMaterial smBaked
                || smBaked.Shader == null || !smBaked.Shader.Code.Contains(ModelBuilder.BakedSkinDefine, StringComparison.Ordinal))
                fails.Add("outline mask (269): BAKED_SKIN copy did not get BAKED_SKIN outline_mask shader");
            else
            {
                using var bt = smBaked.GetShaderParameter(ShaderParam.BakeTex);
                using var bw = smBaked.GetShaderParameter(ShaderParam.BakeWidth);
                using var br = smBaked.GetShaderParameter(ShaderParam.BakeBlockRows);
                using var fc = smBaked.GetShaderParameter(ShaderParam.ForceColor);
                if (!ReferenceEquals(bt.AsGodotObject(), dummyTex) || bw.AsInt32() != 64 || br.AsInt32() != 16
                    || fc.AsVector3().DistanceTo(new Vector3(0f, 1f, 0f)) > 1e-4f)
                    fails.Add($"outline mask (269): BAKED_SKIN params mismatch (bake_width={bw}, bake_block_rows={br}, force_color={fc})");
            }
            if (bakedPlayer.TwinCount != 1)
                fails.Add($"outline mask (269): BakedPlayer.TwinCount={bakedPlayer.TwinCount} while highlighted, want 1");
        }

        maskDraws.HighlightPlaced(1, false);
        if (bakedPlayer.TwinCount != 0)
            fails.Add($"outline mask (269): BakedPlayer.TwinCount={bakedPlayer.TwinCount} after unhighlight, want 0");
        BakedPlayer.Owners.Remove(bakedMi);
        maskDraws.HighlightCube(2, false);
        maskDraws.Detach();
        cubeParent.QueueFree();
        playerRoot.QueueFree();
        root.QueueFree();
        cam.QueueFree();
        GD.Print("interact draws check: outline mask shader (269) verified (opaque flat reuse, alpha-test, morph, billboard, InstanceOutline, black player mask, vc_source 1/2, BAKED_SKIN twin + CustomAabb)");
    }

    /// <summary>02000348_bf: an interact mesh hidden at the load, drawn once registered.</summary>
    void CheckHiddenAtLoad()
    {
        var b = BuildField("02000348_bf");
        var list = b.Live.All.Where(o => o.AssetType == 1 && o.Kind != InteractObjectMessage.KindWatchTower && !o.Entity.Bool("IsVisible", true)).ToList();
        GD.Print($"interact draws check: 02000348_bf {list.Count} interact meshes hidden at the load");
        if (list.Count == 0) { fails.Add("02000348_bf: no interact mesh hidden at the load"); return; }
        foreach (var o in list)
        {
            bool own = b.Fb.InteractMeshDraws.ContainsKey(o.Entity), twin = b.Fb.InteractReactableDraws.ContainsKey(o.Entity);
            GD.Print($"interact draws check: {o.Name}: own model drawn {own}, reactable twin {twin}");
            if (!own && !twin) fails.Add($"{o.Name}: hidden at the load and neither model has draws");
            if (own && b.Draws.ShownOwn(o.Entity) != true) fails.Add($"{o.Name}: hidden at the load and not drawn once registered");
            b.State(o, 2);
            if (b.Draws.Shown(o.Entity) != false) fails.Add($"{o.Name}: state 2 still drawn");
            b.State(o, 1);
            if (b.Draws.Shown(o.Entity) != true) fails.Add($"{o.Name}: state 1 not drawn");
            if (twin && b.Draws.ShownReactable(o.Entity) != true) fails.Add($"{o.Name}: state 1 does not draw its reactable model");
        }
    }

    /// <summary>The field chests' adds as the server sends them (the retail adds' fields: EventCreate_# names, state 1, kind 1,
    /// MS2InteractActor with the chest's animation file, Opened_A and Idle_A, scale 1).</summary>
    void CheckSpawnedChests()
    {
        foreach (var (row, anim, at) in new[] { (11000004, "interaction_chestA_01", new System.Numerics.Vector3(1650, -1350, 600)), (14000015, "interaction_chestA_02", new System.Numerics.Vector3(-450, 300, 600)) })
        {
            string name = "EventCreate_" + row;
            InteractObjectMessage Add() => new()
            {
                Mode = InteractObjectMessage.ModeAdd, Name = name, State = 1, Kind = InteractObjectMessage.KindMesh, RowId = row,
                Position = at, Rotation = new System.Numerics.Vector3(0, 0, 90), Model = "MS2InteractActor", Anim = anim,
                AssetA = "Opened_A", AssetB = "Idle_A", Scale = 1,
            };
            int before = draws.SpawnedActors;
            live.Apply(Add());
            var o = live.ByName(name);
            var actor = draws.Actor(o);
            string what = $"{anim} ({row})";
            if (o == null) { fails.Add($"{what}: the add made no object"); continue; }
            if (actor == null) { fails.Add($"{what}: no actor drawn for the spawned chest"); continue; }
            if (actor.Root.GetParent() != people) fails.Add($"{what}: its actor is not under the field's Characters");
            var want = FieldBuilder.ToGodotPoint(new Ms2.Formats.Model.Vec3(at.X, at.Y, at.Z));
            if (actor.Root.GlobalPosition.DistanceTo(want) > 1) fails.Add($"{what}: drawn at {actor.Root.GlobalPosition}, the add puts it at {want}");
            if (draws.SpawnedActors != before + 1) fails.Add($"{what}: {draws.SpawnedActors} spawned actors after the add, want {before + 1}");
            void Want(string step, bool? drawn, string sequence)
            {
                if (draws.Drawn(o) != drawn) fails.Add($"{what} {step}: drawn {draws.Drawn(o)?.ToString() ?? "null"}, want {drawn}");
                if (sequence != null && actor.Sequence != sequence) fails.Add($"{what} {step}: plays {actor.Sequence ?? "nothing"}, want {sequence}");
            }
            Want("at the add (state 1)", true, "Idle_A");
            GD.Print($"interact draws check: spawned {what} drawn under Characters at {actor.Root.GlobalPosition}, box at state 1 {draws.Box(o) != null}, through states 0, 2, the re-add and the remove");
            State(o, 0); Want("opened (state 0)", true, "Opened_A");
            State(o, 2); Want("hidden (state 2)", false, null);
            // the server's next cycle may add a chest of a name still listed: the new object takes the actor's place
            live.Apply(Add());
            var again = live.ByName(name);
            var second = draws.Actor(again);
            if (again == o || second == null || second == actor) fails.Add($"{what}: the re-add drew no new actor");
            else if (!actor.Root.IsQueuedForDeletion()) fails.Add($"{what}: the replaced chest's actor stays drawn");
            if (draws.SpawnedActors != before + 1) fails.Add($"{what}: {draws.SpawnedActors} spawned actors after the re-add, want {before + 1}");
            live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeRemove, Name = name });
            if (second != null && !second.Root.IsQueuedForDeletion()) fails.Add($"{what}: the removed chest's actor is not freed");
            if (draws.SpawnedActors != before) fails.Add($"{what}: {draws.SpawnedActors} spawned actors after the remove, want {before}");
            if (draws.Box(again) != null) fails.Add($"{what}: the removed chest keeps its box");
            // a re-add the objects take as the same name (they match names in any case) that draws nothing of its own still
            // takes the old actor away
            live.Apply(Add());
            var drawnOne = draws.Actor(live.ByName(name));
            var bare = Add();
            bare.Name = name.ToUpperInvariant();
            bare.Anim = "";
            live.Apply(bare);
            if (drawnOne != null && !drawnOne.Root.IsQueuedForDeletion()) fails.Add($"{what}: an add of the name in other case without an animation file leaves the old actor drawn");
            if (draws.SpawnedActors != before) fails.Add($"{what}: {draws.SpawnedActors} spawned actors after the bare re-add, want {before}");
            live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeRemove, Name = name });
        }
    }

    void Done()
    {
        GD.Print($"interact draws check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetPhysicsProcess(false);
    }

    void State(LiveInteractObject o, byte state) =>
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = o.Name, State = state, Kind = o.Kind });

    void Check()
    {
        var actors = live.All.Where(o => o.AssetType == 2 && o.Kind == InteractObjectMessage.KindMesh).ToList();
        var meshes = live.All.Where(o => o.AssetType == 1 && o.Kind == InteractObjectMessage.KindMesh && draws.ShownOwn(o.Entity) != null).ToList();
        int drawn = actors.Count(o => fnpcs.InteractActors.ContainsKey(o.Entity));
        GD.Print($"interact draws check: {XBlock} {live.All.Count} objects, {actors.Count} actors ({drawn} drawn), {meshes.Count} meshes with instances, {draws.Boxes} boxes");
        if (actors.Count == 0 || meshes.Count == 0) { fails.Add("the field has no interact actor or mesh"); return; }
        if (drawn != actors.Count) fails.Add($"{actors.Count - drawn} interact actors not drawn");

        // the load: vfunc_3(0) on each, the box where the row's normal collision is set
        foreach (var o in live.All.Where(o => LiveInteractObjects.MeshDraw(o, out _, out _, out _)))
            if ((draws.Box(o) != null) != (o.Row.NormalCollision != 0)) fails.Add($"{o.Name}: box {draws.Box(o) != null} at the load, normal collision {o.Row.NormalCollision}");
        foreach (var o in actors.Where(o => fnpcs.InteractActors.ContainsKey(o.Entity)))
        {
            var a = fnpcs.InteractActors[o.Entity];
            if (!a.Root.Visible) fails.Add($"{o.Name}: actor hidden at the load");
            if (a.Sequence != o.AssetA) fails.Add($"{o.Name}: actor plays {a.Sequence ?? "nothing"} at the load, not {o.AssetA}");
        }

        // state 1: the reactable sequence and collision
        var swap = actors.FirstOrDefault(o => fnpcs.InteractActors.ContainsKey(o.Entity) && o.AssetB.Length > 0 && o.AssetB != o.AssetA
                                              && o.Row.NormalCollision != o.Row.ReactableCollision);
        if (swap == null) { fails.Add("no actor with two sequences and two collisions"); return; }
        var sa = fnpcs.InteractActors[swap.Entity];
        State(swap, 1);
        if (sa.Sequence != swap.AssetB) fails.Add($"{swap.Name}: state 1 plays {sa.Sequence}, not {swap.AssetB}");
        if ((draws.Box(swap) != null) != (swap.Row.ReactableCollision != 0)) fails.Add($"{swap.Name}: state 1 box {draws.Box(swap) != null}, reactable collision {swap.Row.ReactableCollision}");
        bool boxAt1 = draws.Box(swap) != null;

        // state 2: hidden, the box and the sequence as they were
        State(swap, 2);
        if (sa.Root.Visible) fails.Add($"{swap.Name}: state 2 still drawn");
        if ((draws.Box(swap) != null) != boxAt1 || sa.Sequence != swap.AssetB) fails.Add($"{swap.Name}: state 2 changed the box or the sequence");
        var m = meshes[0];
        State(m, 2);
        if (draws.Shown(m.Entity) != false) fails.Add($"{m.Name}: mesh state 2 still drawn");
        State(m, 0);
        if (draws.Shown(m.Entity) != true) fails.Add($"{m.Name}: mesh state 0 not drawn again");

        // back to 0, then the remove: hidden and the box gone
        State(swap, 0);
        if (!sa.Root.Visible || sa.Sequence != swap.AssetA) fails.Add($"{swap.Name}: state 0 not drawn with {swap.AssetA}");
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeRemove, Name = swap.Name });
        if (sa.Root.Visible || draws.Box(swap) != null) fails.Add($"{swap.Name}: still drawn or boxed after the remove");
        GD.Print($"interact draws check: {swap.Name} ({swap.AssetA} / {swap.AssetB}, collision {swap.Row.NormalCollision} / {swap.Row.ReactableCollision}) and mesh {m.Name} through states 1, 2, 0 and the remove");
    }

    /// <summary>The MS2InteractMesh asset swap (CInteractMeshObject::vfunc_3 and FUN_1413ff690, interactobject.cpp:781-819 and
    /// :909-921) on the field's instances: which model draws in each state.</summary>
    void CheckMeshSwap()
    {
        var swaps = live.All.Where(o => o.AssetType == 1 && fb.InteractReactableDraws.ContainsKey(o.Entity)).ToList();
        int ownless = swaps.Count(o => !fb.InteractMeshDraws.ContainsKey(o.Entity));
        GD.Print($"interact draws check: {XBlock} {fb.ReactableTwins} reactable twins, {swaps.Count} objects with a reactable model ({ownless} with no model of their own)");
        if (swaps.Count == 0 || ownless == 0 || ownless == swaps.Count) { fails.Add($"{XBlock}: {swaps.Count} swaps, {ownless} with no own model: both kinds wanted"); return; }
        void Expect(LiveInteractObject o, string when, bool own, bool reactable)
        {
            // the instances' switch (TriggerFade.Switch): the headless renderer keeps no instance transforms to read back
            var a = draws.ShownOwn(o.Entity);
            var b = draws.ShownReactable(o.Entity);
            if (a != null && a != own) fails.Add($"{o.Name}: {when}: its own model drawn {a}, wanted {own}");
            if (b != reactable) fails.Add($"{o.Name}: {when}: its reactable model drawn {b?.ToString() ?? "none"}, wanted {reactable}");
        }
        foreach (var o in swaps)
        {
            if (o.State == 0) Expect(o, "the load", true, false);
            State(o, 1);
            Expect(o, "state 1", false, true);
            State(o, 2);
            Expect(o, "state 2", false, false);
            State(o, 1);
            Expect(o, "state 1 after 2", false, true);
            State(o, 2);
            State(o, 0);
            Expect(o, "state 0 after 2", true, false);
        }
        GD.Print($"interact draws check: {string.Join(", ", swaps.Select(o => o.Name[..8]))} through the load and states 1, 2, 1, 2, 0");
    }

    /// <summary>The watch towers: CInteractWatchTowerObject::vfunc_3 and vfunc_11 (interactobject.cpp:1721-1773) through
    /// LiveInteractObjects.Tick and FieldInteractDraws.Apply.</summary>
    void CheckWatchTowers()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var map = FieldMap.Load(packs, new FlatLibrary(packs), TowerXBlock);
        var people = new Node3D { Name = "Towers" };
        AddChild(people);
        var tnpcs = new FieldNpcs(packs, AssetIndex.For(packs), builder);
        tnpcs.PlaceActors(people, map);
        var tdraws = new FieldInteractDraws(new Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>>(), null);
        AddChild(tdraws.Fader);   // freed with the scene
        var host = new Host { Draws = tdraws };
        var towers = new LiveInteractObjects(host, InteractObjectTable.Shared(packs));
        towers.Attach(map.Entities);
        tdraws.Bind(towers, tnpcs.InteractActors);
        var list = towers.All.Where(o => o.Kind == InteractObjectMessage.KindWatchTower && o.AssetType == 2).ToList();
        int drawn = list.Count(o => tnpcs.InteractActors.ContainsKey(o.Entity));
        GD.Print($"interact draws check: {TowerXBlock} {list.Count} watch towers ({drawn} drawn)");
        if (list.Count == 0 || drawn != list.Count) { fails.Add($"{TowerXBlock}: {list.Count} watch towers, {drawn} drawn"); return; }
        var t = list.First(o => o.AssetA != o.AssetB && o.AssetB.Length > 0);
        var a = tnpcs.InteractActors[t.Entity];
        void Expect(string what, string sequence)
        {
            if (a.Sequence != sequence) fails.Add($"{t.Name}: {what}: plays {a.Sequence ?? "nothing"}, not {sequence}");
            if (!a.Root.Visible) fails.Add($"{t.Name}: {what}: hidden");
        }
        void Set(byte state) =>
            towers.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = t.Name, State = state, Kind = t.Kind });
        var far = new Ms2.Formats.Model.Vec3(t.Position.X + 2000, t.Position.Y, t.Position.Z);
        var near = new Ms2.Formats.Model.Vec3(t.Position.X + 1999, t.Position.Y, t.Position.Z + 5000);
        Expect("the load", t.AssetA);
        Set(1);
        Expect("state 1 with no player", t.AssetA);
        host.HasPlayer = true;
        towers.Tick(far, false);
        Expect("state 1, 2000 away", t.AssetA);
        towers.Tick(near, false);
        Expect("state 1, near", t.AssetB);
        Set(0);
        Expect("state 0, near", t.AssetA);
        Set(2);
        Expect("state 2, near", t.AssetB);
        towers.Tick(far, false);
        Set(0);
        Expect("state 0 after going away", t.AssetB);
        GD.Print($"interact draws check: watch tower {t.Name} ({t.AssetA} / {t.AssetB}) near and far through states 1, 0, 2 and 0");
    }

    /// <summary>A host with no player unless set: no checks pass, nothing is sent.</summary>
    sealed class Host : IInteractHost
    {
        public bool HasPlayer { get; set; }
        public bool IsRestricted(int kind) => false;
        public int FieldId => 0;
        public ushort Channel => 1;
        public long NowMs => 0;
        public int PlayerStateId => 1;
        public bool PlayerRiding => false;
        public bool RideOffForInteract(int rowId, string name) => false;
        public int LocalObjectId => -1;
        public bool ItemExists(int itemId) => true;
        public bool IsInteractObjectShutdown(int fieldId, int rowId) => false;
        public void FlushPlayerState() { }
        public float MasteryInteractionDistance => 300;
        public QuestMaskTable.QuestStatus QuestStatusOf(int questId) => QuestMaskTable.QuestStatus.Absent;
        public bool HasRequiredItem(uint code, int rank, uint consume) => false;
        public bool HasAdditionalEffect(uint effectId, ushort level) => false;
        public string AdditionalEffectName(uint effectId, ushort level) => "";
        public bool IsPartyLeader => false;
        public int MasteryGrade(int masteryType) => 0;
        public bool HasHomeInteractPrivilege(int rowId) => false;
        public int OwnPvpPoint => 0;
        public bool CanGatherRecipe(int recipeId) => false;
        public void Send(IOutPacket packet) { }
        public string Common(int id) => "";
        public string CommonByKey(string key) => "";
        public string ItemName(uint itemCode) => "";
        public string InteractActionName(int rowId) => "";
        public string InteractNoticeText(int nameId) => "";
        public string MasteryTypeName(int type) => "";
        public string MasteryGradeName(int type, int value) => "";
        public void SystemNotice(string text, int style = 1) { }
        public void ChatNotice(string text) { }
        public bool StartCasting(ICastingEventListener listener, string text, int durationMs) => false;
        public void CancelCasting() { }
        public void PlayPlayerAnim(string animName, bool loop) { }
        public void StopPlayerInteractAnim() { }
        public void OnObjectStateChanged(LiveInteractObject obj) => Draws?.Apply(obj);
        public void OnObjectRemoved(LiveInteractObject obj) => Draws?.Remove(obj);
        public void OnObjectSuccessEffect(LiveInteractObject obj, string effectAsset) { }
        public int OnOpenUiDialog(string swf, string value) => 0;
        public void OnGuideTrigger(int triggerType, int rowId) { }
        public void StillOpen(string what) { }
        public FieldInteractDraws Draws;
    }
}
