using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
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
