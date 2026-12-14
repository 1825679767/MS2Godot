using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui;
using Ms2.Ui.Skills;
using Ms2Godot.Net;
using Ms2Godot.Movement;
using Ms2Godot.World;
using V3 = System.Numerics.Vector3;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/hit_sight.tscn, game data) of the field's sight range and bushes on the other players and npcs
/// through RemoteLayer, the way a field feeds them:
/// - damage numbers: an npc target outside the field's sight range gets none in the modes 1, 3 and 6, as a player's
///   (FUN_141671c20 / OnDotDamageRecord / OnSplashDamageRecord run for npcs too, pcbase.cpp:3930, :3962, :3970);
/// - the sight band (UpdateNpcVisibility, worldservice_1.cpp:7839-7945): a player or npc outside it, on the ground plane or
///   by the up / down limits, is hidden; inside the edge band it is not; without the property every one shows again;
/// - an npc whose buff list hides it (AdditionalCliList::IsHidden);
/// - a player in another bush (UpdateZoneFading, :8064-8146), not when the own pc is in the same one, nor for 3 s after a hit;
/// - the bush fade: the own pc and any player in a bush at min(buff alpha, AutoHideGroupAlpha), back out of it, on a hit or
///   in the state 0x10; the own pc's own band test (dead: hide reason 7; its own edge band);
/// - the target lock's query (no flag 4) skips every hidden one; the hit fills' (flag 4) keep them (basecollision.cpp:797-805).
/// The new hooks are set by name, so the check builds and fails without them. Quits with 0 when all hold, else 1.
/// </summary>
public partial class HitSightCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const int Near = 5, Far = 6, InBush = 9, NpcNear = 20, NpcFar = 21, NpcHidden = 22, Self = 1;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    RemoteLayer layer;
    NpcLayer npcs;
    Field field;
    FieldProperty.SightRange band;
    V3 own;
    readonly NxController.FaceGrids faceGrids = new();

    public override void _Ready()
    {
        // a throw in the set up or the run fails the check (no data, a missing pack) instead of leaving the scene running
        PackSet packs;
        try { packs = SetUp(); }
        catch (System.Exception ex) { fails.Add($"set up: {ex.GetType().Name}: {ex.Message}"); Done("no run"); return; }
        _ = Guarded(packs);
    }

    async System.Threading.Tasks.Task Guarded(PackSet packs)
    {
        try { await Run(packs); }
        catch (System.Exception ex) { fails.Add($"run: {ex.GetType().Name}: {ex.Message}"); Done("run threw"); }
    }

    PackSet SetUp()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        field = new FieldStub(packs);
        AddChild(field);
        var floor = new StaticBody3D { CollisionLayer = 1, Position = new Vector3(0, -50, 0) };
        floor.SetMeta(FieldBuilder.GroupMeta, 0);
        var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(8000, 100, 8000) } };
        FieldBuilder.TagGround(cs, "stone");
        floor.AddChild(cs);
        field.AddChild(floor);
        layer = new RemoteLayer(field, builder, 1);
        npcs = (NpcLayer)typeof(RemoteLayer).GetField("npcs", Private).GetValue(layer);
        // the local player at the origin: the damage numbers' sight test reads it (UpdateMagicPlayerPos)
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        var pc = Player.Create(visual, anim, faceGrids);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        layer.OwnPosition = () => own;
        layer.SightRange = () => band?.Range;
        layer.Numbered = (_, _, _) => { };
        typeof(RemoteLayer).GetField("isObject", Private)?.SetValue(layer, (System.Func<int, bool>)(_ => true));
        var bandHook = typeof(RemoteLayer).GetField("SightBand");
        Check(bandHook != null, "the layer has no sight band hook (RemoteLayer.SightBand)");
        bandHook?.SetValue(layer, (System.Func<FieldProperty.SightRange>)(() => band));
        // the own pc in both passes: its state, buff alpha and unforced SetAlpha, as the live session wires them
        self = pc;
        layer.Tracker.Entered(Self);
        layer.OwnStateId = () => ownState;
        Hook("OwnPlayer", (System.Func<Player>)(() => self));
        Hook("OwnBuffAlpha", (System.Func<float>)(() => 1f));
        Hook("OwnSetAlpha", (System.Action<float>)(a => { ownAlpha = a; ownWrites++; NodeFade.Set(self.Visual, a, false); }));
        return packs;
    }

    Player self;
    int ownState;
    float ownAlpha = 1f;
    int ownWrites;

    void Hook(string name, object value)
    {
        var f = typeof(RemoteLayer).GetField(name);
        Check(f != null, $"the layer has no own pc hook (RemoteLayer.{name})");
        f?.SetValue(layer, value);
    }

    /// <summary>The body alpha a fade left on <paramref name="visual"/>'s meshes: the first faded mesh's, 1 with none faded.</summary>
    static float BodyAlpha(Node visual)
    {
        var meshes = new List<MeshInstance3D>();
        NodeFade.Collect(visual, meshes);
        foreach (var mi in meshes)
            if (NodeFade.Active(mi) && NodeFade.AlphaOf(mi) is { } a) return a;
        return 1f;
    }

    float UserAlpha(int id)
    {
        var users = (IDictionary)typeof(RemoteLayer).GetField("users", Private).GetValue(layer);
        var r = users[id];
        return BodyAlpha(r?.GetType().GetField("Visual")?.GetValue(r) as Node);
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    static FieldAddUser User(int id, V3 at)
    {
        var u = new FieldAddUser { ObjectId = id, Position = at, User = new UserBlock { Name = "r" + id, CharacterId = 100 + id, Gender = 1 } };
        u.Stats[0].Health = 100; u.Stats[2].Health = 100;
        return u;
    }

    void AddNpc(int obj, int npcId, V3 at)
    {
        var n = new FieldAddNpc { ObjectId = obj, NpcId = npcId, Position = at };
        n.Stats[0] = (100, 0); n.Stats[1] = (100, 0); n.Stats[2] = (100, 0);
        layer.Tracker.Events.Enqueue(new NpcAddedEvent(0, n));
    }

    readonly List<HitCandidate> cands = new();
    readonly List<HitCandidate> picked = new();

    Dictionary<int, bool> Hidden()
    {
        cands.Clear();
        layer.HitCandidates(cands);
        var d = new Dictionary<int, bool>();
        foreach (var c in cands) d[c.Id] = c.Hidden;
        return d;
    }

    /// <summary>SkillHit.Query's ids with the own pc as the caster: target kind 1 | 2 (hostile or friendly), with or without 4.</summary>
    HashSet<int> Query(bool includeHidden)
    {
        cands.Clear();
        layer.HitCandidates(cands);
        cands.Add(new HitCandidate { Id = Self, IsOwner = true, Kind = HitKind.Pc, Team = 1, Hp = 1 });
        SkillHit.Query(cands.ToArray(), includeHidden ? 7 : 3, 0, picked);
        var s = new HashSet<int>();
        foreach (var c in picked) if (c.Id != Self) s.Add(c.Id);
        return s;
    }

    string Show(Dictionary<int, bool> h)
    {
        var parts = new List<string>();
        foreach (var (id, v) in h) parts.Add($"{id}:{(v ? "hidden" : "shown")}");
        return string.Join(" ", parts);
    }

    async System.Threading.Tasks.Task Run(PackSet packs)
    {
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        int npcId = 0;
        foreach (int id in new[] { 21000001, 21000002, 21000003, 21000004, 21000005, 11000001, 11000002, 11000003 })
            if (new NpcTable(packs).Find(id) != null) { npcId = id; break; }
        if (npcId == 0) { Done("no candidate npc"); return; }
        int skill = 0;
        foreach (uint id in tables.SkillDamage.SkillIds)
            if (tables.SkillDamage.Get((int)id, 1, 0, 0)?.HasDamage == true) { skill = (int)id; break; }
        if (skill == 0) { Done("no skill with damage"); return; }

        // client space, z up: near ones 100 off, far ones 2000 off, the bush 1500 along x
        foreach (var (id, at) in new[] { (Near, new V3(100, 0, 0)), (Far, new V3(2000, 0, 0)), (InBush, new V3(1500, 0, 0)) })
            layer.Tracker.Events.Enqueue(new UserAddedEvent(0, User(id, at), false));
        AddNpc(NpcNear, npcId, new V3(0, 100, 0));
        AddNpc(NpcFar, npcId, new V3(0, 2000, 0));
        AddNpc(NpcHidden, npcId, new V3(-100, 0, 0));
        for (int i = 0; i < 60; i++) await Frame();
        foreach (int id in new[] { NpcNear, NpcFar, NpcHidden })
            Check(typeof(NpcLayer).GetMethod("ClientPosition")?.Invoke(npcs, new object[] { id }) != null,
                $"npc {id} has no body (or no NpcLayer.ClientPosition)");

        // the bush: two cells under the player at 1500 (the floor's top is z 0, a pc there may round into z -1)
        var bushes = typeof(Field).GetProperty("Bushes")?.GetValue(field);
        Check(bushes != null, "the field has no bushes (Field.Bushes)");
        var add = bushes?.GetType().GetMethod("Add");
        add?.Invoke(bushes, new object[] { new V3(1500, 0, 10), 251 });
        add?.Invoke(bushes, new object[] { new V3(1500, 0, -160), 251 });

        // the npc's buff list with a <Motion hide=1> effect
        var hide = AdditionalLevelData.Load(System.Xml.Linq.XElement.Parse("<level level=\"1\"><Motion hide=\"1\"/></level>"), null);
        var list = new AdditionalBuffList((id, lv) => id == 7 ? hide : null);
        list.Apply(new BuffPacket(BuffPacket.Add, NpcHidden, 1, NpcHidden, 0, new BuffState(0, uint.MaxValue, 7, 1, 1, 1), 0));
        ((IDictionary)typeof(RemoteLayer).GetField("npcBuffs", Private).GetValue(layer))[NpcHidden] = list;

        // ---- damage numbers in a 450 sight range ----
        band = new FieldProperty.SightRange(450, 30000, 30000, 115, false, 100, false);
        SkillDamage Cast(byte mode, params int[] targets)
        {
            var d = new SkillDamage { Mode = mode, OwnerId = 99, SkillId = skill, Level = 1, Motion = 0, AttackPoint = 0 };
            foreach (int t in targets) d.Targets.Add(new HitTarget(t, new[] { new Hit(0, 10) }, default, default));
            return d;
        }
        // a dot as SkillDamage.Read makes it: its one target is the dot's target with the dot's hit
        SkillDamage Dot(int target)
        {
            var d = new SkillDamage { Mode = 3, OwnerId = 99, TargetId = target, DotHit = new Hit(0, 10) };
            d.Targets.Add(new HitTarget(target, new[] { d.DotHit }, default, default));
            return d;
        }
        async System.Threading.Tasks.Task<List<int>> Numbers(SkillDamage d)
        {
            // the records' numbers before the battle options' show test (the owner here is no one the options show)
            var made = (List<Ms2.Ui.Hud.DamageNumber>)typeof(RemoteLayer).GetField("numbers", Private).GetValue(layer);
            made.Clear();
            layer.Tracker.Events.Enqueue(new SkillDamageEvent(0, d));
            await Frame();
            var ids = new List<int>();
            foreach (var n in made) ids.Add(n.TargetId);
            return ids;
        }
        var all = new[] { Near, Far, NpcNear, NpcFar };
        foreach (byte mode in new byte[] { 1, 6 })
        {
            var got = await Numbers(Cast(mode, all));
            Check(got.Contains(Near) && got.Contains(NpcNear), $"mode {mode}: no number on the near targets ({string.Join(",", got)})");
            Check(!got.Contains(Far), $"mode {mode}: a number on the far player");
            Check(!got.Contains(NpcFar), $"mode {mode}: a number on the npc outside the sight range");
        }
        foreach (int t in new[] { NpcNear, NpcFar })
        {
            var got = await Numbers(Dot(t));
            Check(got.Contains(t) == (t == NpcNear), $"mode 3: a dot on npc {t} gave {got.Count} numbers");
        }

        // ---- the sight band ----
        var h = Hidden();
        Check(h.GetValueOrDefault(Near) == false && h.GetValueOrDefault(NpcNear) == false, $"band: a near one is hidden ({Show(h)})");
        Check(h.GetValueOrDefault(Far) && h.GetValueOrDefault(NpcFar), $"band: a far one is not hidden ({Show(h)})");
        Check(h.GetValueOrDefault(NpcHidden), $"the npc whose buff list hides it is not hidden ({Show(h)})");
        var lockSet = Query(false);
        var fillSet = Query(true);
        Check(lockSet.SetEquals(new[] { Near, NpcNear }), $"the target lock's query took {string.Join(",", lockSet)}, not {Near},{NpcNear}");
        foreach (int id in new[] { Near, Far, NpcNear, NpcFar, NpcHidden })
            Check(fillSet.Contains(id), $"the hit fill's query (flag 4) dropped {id}");

        // the down and up limits: the own pc 1000 above or below the rest with up / down 300
        band = new FieldProperty.SightRange(450, 300, 300, 115, false, 100, false);
        own = new V3(0, 0, 1000);
        await Frame();
        h = Hidden();
        Check(h.GetValueOrDefault(Near) && h.GetValueOrDefault(NpcNear), $"band: 1000 below the own pc is not hidden ({Show(h)})");
        own = new V3(0, 0, -1000);
        await Frame();
        h = Hidden();
        Check(h.GetValueOrDefault(Near) && h.GetValueOrDefault(NpcNear), $"band: 1000 above the own pc is not hidden ({Show(h)})");
        own = new V3(0, 0, 350);   // 50 past the down limit: the edge band, shown
        await Frame();
        h = Hidden();
        Check(!h.GetValueOrDefault(Near) && !h.GetValueOrDefault(NpcNear), $"band: in the edge band is hidden ({Show(h)})");

        // no property: shown again (the bush player aside)
        band = null;
        own = default;
        await Frame();
        h = Hidden();
        Check(!h.GetValueOrDefault(Far) && !h.GetValueOrDefault(NpcFar) && !h.GetValueOrDefault(Near),
            $"without the band a far one stays hidden ({Show(h)})");

        // ---- the bush ----
        Check(h.GetValueOrDefault(InBush), $"bush: the player in a bush is shown to the own pc outside ({Show(h)})");
        Check(!Query(false).Contains(InBush) && Query(true).Contains(InBush), "bush: the target lock's query took the player in a bush");
        own = new V3(1500, 0, 0);
        await Frame();
        h = Hidden();
        Check(!h.GetValueOrDefault(InBush), $"bush: the player in the own pc's bush is hidden ({Show(h)})");
        own = default;
        await Frame();
        Check(Hidden().GetValueOrDefault(InBush), "bush: hidden again with the own pc out");
        await Numbers(Cast(1, InBush));
        await Frame();
        h = Hidden();
        Check(!h.GetValueOrDefault(InBush), $"bush: the player hit just now is hidden ({Show(h)})");
        var dotAt = Time.GetTicksMsec();
        while (Time.GetTicksMsec() - dotAt < 3200) await Frame();
        Check(Hidden().GetValueOrDefault(InBush), "bush: 3 s after the hit the player is still shown");
        await Numbers(Dot(InBush));
        await Frame();
        Check(!Hidden().GetValueOrDefault(InBush), "bush: a dot on the player did not show it");


        // ---- the bush fade (UpdateZoneFading, worldservice_1.cpp:8077-8134): any pc in a bush at min(buff, 0.6) ----
        while (Time.GetTicksMsec() - dotAt < 6600) await Frame();   // the dot's 3 s are over
        await Frame();
        Check(System.MathF.Abs(UserAlpha(InBush) - 0.6f) < 1e-4f, $"bush fade: the player in a bush has alpha {UserAlpha(InBush)}, not 0.6");
        Check(UserAlpha(Near) == 1f, $"bush fade: the player out of every bush has alpha {UserAlpha(Near)}");
        own = new V3(1500, 0, 0);   // the own pc in the same bush: the other shows, still faded; the own pc fades too
        await Frame();
        Check(!Hidden().GetValueOrDefault(InBush) && System.MathF.Abs(UserAlpha(InBush) - 0.6f) < 1e-4f,
            $"bush fade: in the own pc's bush the player is not shown at 0.6 ({UserAlpha(InBush)})");
        Check(System.MathF.Abs(ownAlpha - 0.6f) < 1e-4f && System.MathF.Abs(BodyAlpha(self.Visual) - 0.6f) < 1e-4f,
            $"bush fade: the own pc in a bush has alpha {ownAlpha} (body {BodyAlpha(self.Visual)}), not 0.6");
        int writes = ownWrites;
        await Frame();
        Check(ownWrites == writes, "bush fade: the own pc's fade is written again on a frame with no change");
        int ownHits = layer.OwnHitCount;
        await Numbers(Cast(1, Self));   // a hit on the own pc: its fade delay (MyPC::vfunc_113)
        await Frame();
        Check(ownAlpha == 1f, $"bush fade: the own pc hit just now keeps alpha {ownAlpha}");
        // one vfunc_113 per record on the own pc: a cast's target and a dot's one target (SkillDamage.Read) each once
        Check(layer.OwnHitCount - ownHits == 1, $"bush fade: a cast on the own pc ran its hit {layer.OwnHitCount - ownHits} times, not once");
        ownHits = layer.OwnHitCount;
        await Numbers(Dot(Self));
        Check(layer.OwnHitCount - ownHits == 1, $"bush fade: a dot on the own pc ran its hit {layer.OwnHitCount - ownHits} times, not once");
        ownHits = layer.OwnHitCount;
        await Numbers(Dot(InBush));
        Check(layer.OwnHitCount == ownHits, "bush fade: a dot on another player ran the own pc's hit");
        ownState = AutoHideZones.StateNoFade;
        await Numbers(Cast(1, InBush));
        await Frame();
        Check(UserAlpha(InBush) == 1f, $"bush fade: the player hit just now keeps alpha {UserAlpha(InBush)}");
        var hitAt = Time.GetTicksMsec();
        while (Time.GetTicksMsec() - hitAt < 3200) await Frame();
        Check(ownAlpha == 1f, $"bush fade: the own pc in the state 0x10 faded ({ownAlpha})");
        Check(System.MathF.Abs(UserAlpha(InBush) - 0.6f) < 1e-4f, $"bush fade: 3 s after the hit the player has alpha {UserAlpha(InBush)}");
        ownState = 0;
        await Frame();
        Check(System.MathF.Abs(ownAlpha - 0.6f) < 1e-4f, $"bush fade: the own pc out of the state 0x10 has alpha {ownAlpha}");
        own = default;
        await Frame();
        Check(ownAlpha == 1f && BodyAlpha(self.Visual) == 1f, $"bush fade: the own pc out of the bush has alpha {ownAlpha}");

        // ---- the own pc's own band test (UpdateNpcVisibility on MyPC, worldservice_1.cpp:7839-7945) ----
        own = new V3(-3000, 0, 0);   // out of the other players' way
        band = new FieldProperty.SightRange(450, 30000, 30000, 115, false, 100, false);
        ownState = FieldSightBand.StateDead;
        await Frame();
        Check(self.HasHideReason(FieldSightBand.HideReason), "own band: the dead own pc has no hide reason 7");
        ownState = 0;
        await Frame();
        Check(!self.HasHideReason(FieldSightBand.HideReason), "own band: the living own pc keeps the hide reason 7");
        band = new FieldProperty.SightRange(450, 30000, 30, 115, false, 100, false);
        ownState = 0x1b;   // the viewer 75 above the own pc: 45 past the down limit of 30, the edge band
        await Frame();
        float edge = 1f - 45f / 115f;
        Check(System.MathF.Abs(ownAlpha - edge) < 1e-4f && !self.HasHideReason(FieldSightBand.HideReason),
            $"own band: the own pc in its own edge band has alpha {ownAlpha}, not {edge}");
        ownState = 0;

        // ---- the war fog (CWarFogEffect, made and moved by FUN_141bd6810, worldservice_1.cpp:7814-7816) ----
        band = new FieldProperty.SightRange(450, 30000, 30000, 115, true, 45, false);
        await Frame();
        var fog = layer.GetNodeOrNull<WarFog>("WarFog");
        Check(fog != null, "war fog: no fog with the sight range");
        if (fog != null)
        {
            var mat = fog.Mesh?.SurfaceGetMaterial(0) as StandardMaterial3D;
            Check(fog.Visible && fog.Mesh?.GetSurfaceCount() == 1 && fog.Ring.Radius == 450f && System.MathF.Abs(fog.Ring.Alpha - 0.45f) < 1e-6f,
                $"war fog: visible {fog.Visible}, radius {fog.Ring.Radius}, alpha {fog.Ring.Alpha}");
            Check(mat is { NoDepthTest: true }, "war fog: the round ring keeps the depth test");
            Check(fog.Position.X == own.X && fog.Position.Z == -own.Y, $"war fog: at {fog.Position}, not over the own pc {own}");
            int built = fog.Built, refits = fog.Refits;
            await Frame();
            Check(fog.Built == built && fog.Refits == refits, "war fog: the round ring was built or refit again with nothing changed");
            // the frame's cost, unfitted (what the Maple2 server sends: Opaque false): no managed bytes
            var ray = (WarFogRing.RayCast)typeof(RemoteLayer).GetField("warFogRay", Private).GetValue(layer);
            var at = new System.Numerics.Vector3(own.X, own.Y, own.Z);
            for (int i = 0; i < 50; i++) fog.Update(450, true, 45, false, at, true, 1000, ray);
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 300; i++) fog.Update(450, true, 45, false, at, true, 1000, ray);
            long bytes = System.GC.GetAllocatedBytesForCurrentThread() - before;
            Check(bytes == 0, $"war fog: 300 unfitted updates allocated {bytes} B");
            GD.Print($"war fog: unfitted update {bytes} B over 300");

            // a fitted ring is laid against the map: a wall 300 along +x stops column 0 (the ray's hit + 50)
            var wall = new StaticBody3D { CollisionLayer = 1, Position = new Vector3(own.X + 310, 100, -own.Y) };
            wall.SetMeta(FieldBuilder.GroupMeta, 0);
            wall.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(20, 400, 400) } });
            field.AddChild(wall);
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            band = new FieldProperty.SightRange(450, 30000, 30000, 115, true, 45, true);
            await Frame();   // after a physics frame this one's process_frame comes before the layer's _Process
            await Frame();
            // the build sets m_nTick (:191): the first refit comes more than 10 ms later
            await ToSignal(GetTree().CreateTimer(0.03), SceneTreeTimer.SignalName.Timeout);
            await Frame();
            mat = fog.Mesh?.SurfaceGetMaterial(0) as StandardMaterial3D;
            var p0 = fog.Ring.Positions[0];
            var p1 = fog.Ring.Positions[1];
            var half = fog.Ring.Positions[32 * 3];
            Check(System.MathF.Abs(p0.X - 350f) < 0.5f && p0 == p1, $"war fog: the fitted column 0 is at {p0} / {p1}, not 350 (the wall's face + 50)");
            Check(System.MathF.Abs(half.Length() - 400f) < 0.5f, $"war fog: the free column 32 is at {half.Length()}, not 400");
            Check(mat is { NoDepthTest: false } && fog.Built > built, $"war fog: fitted depth test {mat?.NoDepthTest}, builds {fog.Built}");
            refits = fog.Refits;
            await ToSignal(GetTree().CreateTimer(0.05), SceneTreeTimer.SignalName.Timeout);
            await Frame();
            Check(fog.Refits > refits, "war fog: the fitted ring was not refit 50 ms later (m_nTick + 10)");
            wall.QueueFree();

            // high over the ground point the fog is hidden (SetVisible(closeEnough), own.z - ground.z < 1500)
            layer.OwnGroundDistance = () => 2000f;
            await Frame();
            Check(!fog.Visible, "war fog: shown 2000 over the ground");
            layer.OwnGroundDistance = () => 0f;
        }
        band = null;
        await Frame();
        Check(ownAlpha == 1f && !self.HasHideReason(FieldSightBand.HideReason), $"own band: the band gone leaves the own pc at {ownAlpha}");
        await Frame();
        Check(layer.GetNodeOrNull<WarFog>("WarFog") == null, "war fog: kept after the sight range went away");

        Done($"npc {npcId}, skill {skill}, bush player at {PcPos(InBush)}");
    }

    string PcPos(int id)
    {
        var users = (IDictionary)typeof(RemoteLayer).GetField("users", Private).GetValue(layer);
        var r = users[id];
        var pc = r?.GetType().GetField("Pc").GetValue(r) as RemotePc;
        return pc?.Position.ToString() ?? "none";
    }

    void Done(string head)
    {
        GD.Print($"hit sight: {head}");
        GD.Print(fails.Count == 0 ? "hit sight: ok" : "hit sight: FAIL");
        foreach (var f in fails) GD.Print("  " + f);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
