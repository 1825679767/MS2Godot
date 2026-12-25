using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using SkillMotion = Ms2.Formats.World.SkillMotion;
using V3 = System.Numerics.Vector3;

namespace Ms2Godot.Tests;

/// <summary>
/// What the effects of a fight cost (res://tests/effect_fight_cost.tscn, in a window: a headless run draws nothing). For each
/// player count of MS2_FIGHT_PLAYERS (default 10,30): that many other players round two bosses (Black Bean and, where the data
/// has it, Blue Rook) cast the skills of their jobs in turn, one every 45 frames each, through the layer a server's packets go
/// through (RemoteLayer: the motions' and their keys' effects); a quarter second later the motion's hit effects play on a boss
/// under the data set's throttle; the bosses cast their own skills. The frame's time is fixed (1/60 s a frame), the bodies are
/// not drawn. In turn, MS2_FIGHT_ROUNDS times (default 5), 360 frames each after they settled:
/// - all: everything drawn; - no effects: the same casts from a skill table without effect files, no hits;
/// - without quads, mesh particles, meshes, ground, trails, glow: the nodes of that kind go on but are not drawn;
/// - without clear meshes: a mesh whose alpha is at 0 and that shows nothing then is not drawn (it is drawn in "all").
/// Every turn starts the same casts over, so all see the same fight.
/// Printed: the medians of main and render thread CPU time and GPU time and their difference to "all", the live effects by kind,
/// the time and bytes of the effects' own step, the starts. MS2_FIGHT_HOLD=seconds: then "all" runs on that long between two
/// marker lines, for a profiler outside. MS2_FIGHT_SHOT=prefix: a picture of each case. MS2_FIGHT_PIXELS=n: instead, at n
/// stopped moments, how many pixels the clear meshes change (0: they show nothing). Quits with 0 when casts and hits played.
/// </summary>
public partial class EffectFightCostCheck : Node
{
    const int Self = 1, Bean = 101, Rook = 102, Window = 360, CastEvery = 45, HitAfter = 15, BossEvery = 150;
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly string[] Modes = { "all", "no effects", "without quads", "without mesh particles", "without meshes", "without ground", "without trails", "without glow", "without clear meshes" };

    readonly List<string> fails = new();
    readonly List<(int Due, string File, int Boss, bool Npc)> hits = new();
    HitEffectThrottle throttle = new();
    readonly HashSet<GeometryInstance3D> hidden = new();
    SubViewport screen;
    Rid view;
    PackSet packs;
    ModelBuilder builder;
    FieldStub field;
    RemoteLayer layer;
    CombatLayer combat;
    SkillTable real, bare;
    List<(int Skill, int Motion, SkillMotion M)>[] casts;
    List<(int Skill, int Motion, SkillMotion M)>[] bossCasts;
    readonly int[] castAt = new int[64];
    int players, tick, mode, played;
    long cast;
    bool throttled;

    static string Env(string name, string or) => System.Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : or;
    static int Num(string name, int or) => int.Parse(Env(name, or.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
    static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
    async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    public override void _Ready() => _ = Guarded();

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "effect fight cost: ALL OK" : $"effect fight cost: {fails.Count} failed");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        AddChild(screen = new SubViewport { Size = new Vector2I(1920, 1080), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always });
        view = screen.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(view, true);
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        CpuClock.FindRenderThread();
        // drawn by Step without a present: on a virtual display the driver spins in the present until the GPU is done, which
        // would count as the render thread's work
        RenderingServer.RenderLoopEnabled = false;
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        FieldShadows.Begin(packs, 0);
        var ground = new StaticBody3D { CollisionLayer = 1 };
        var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(20000, 100, 20000) }, Position = new Vector3(0, -50, 0) };
        FieldBuilder.TagGround(shape, "stone");
        ground.AddChild(shape);
        screen.AddChild(ground);
        // a floor to blend over, as in a field
        screen.AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(8000, 8000) }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.35f, 0.4f, 0.3f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded } });
        foreach (var (name, v) in new[] { ("ms2_ambient", new Vector3(0.45f, 0.45f, 0.5f)), ("ms2_sun_color", new Vector3(0.8f, 0.8f, 0.75f)), ("ms2_sun_ambient", new Vector3(0.2f, 0.2f, 0.25f)), ("ms2_sun_dir", new Vector3(-0.3f, -0.8f, -0.5f)) })
            RenderingServer.GlobalShaderParameterSet(name, v);
        // the play camera's distance and fall over the middle of the fight
        var cam = new Camera3D { Far = 20000, Fov = 40, Compositor = Ms2Bloom.GammaOut() };
        screen.AddChild(cam);
        cam.LookAtFromPosition(new Vector3(0, 1050, 1250), new Vector3(0, 80, 0));
        cam.Current = true;
        real = SkillTable.For(packs);
        throttled = !DamageHitEffects.WithoutThrottle(false, Gms2);
        foreach (var n in Env("MS2_FIGHT_PLAYERS", "10,30").Split(',', StringSplitOptions.RemoveEmptyEntries)) await Case(int.Parse(n, CultureInfo.InvariantCulture));
    }

    bool Gms2 => Settings.DataDir.Contains("GMS2", StringComparison.OrdinalIgnoreCase);

    static IEnumerable<string> Files(SkillMotion m) =>
        new[] { m.MotionEffect, m.EndEffect, m.LoopKeepEffect, m.LoopEndEffect, m.LoopEffect }.Concat(m.TagEffects?.Values ?? Enumerable.Empty<string>()).Concat(m.HitEffects).Where(f => !string.IsNullOrEmpty(f));

    /// <summary>The motions with a sequence of <paramref name="ids"/>' skills that name effect files, at most <paramref name="most"/> skills.</summary>
    List<(int, int, SkillMotion)> Motions(IEnumerable<int> ids, int most)
    {
        var to = new List<(int, int, SkillMotion)>();
        int skills = 0;
        foreach (int id in ids)
        {
            int n = real.MotionCount(id, 1), before = to.Count;
            for (int i = 0; i < n && i < 4; i++)
                if (real.Motion(id, 1, i) is { } m && !string.IsNullOrEmpty(m.SequenceName) && Files(m).Any()) to.Add((id, i, m));
            if (to.Count > before && ++skills == most) break;
        }
        return to;
    }

    /// <summary>The same motions with no effect files.</summary>
    SkillTable Bare()
    {
        var t = new SkillTable();
        var f = typeof(SkillTable).GetField("skills", Private);
        var from = (System.Collections.IDictionary)f.GetValue(real);
        var to = (System.Collections.IDictionary)f.GetValue(t);
        var clone = typeof(object).GetMethod("MemberwiseClone", Private);
        foreach (int id in casts.Concat(bossCasts).SelectMany(l => l).Select(c => c.Skill).Distinct())
        {
            object skill = from[id];
            var levels = new List<SkillLevelRow>();
            foreach (var row in real.Levels(id))
            {
                var r = (SkillLevelRow)clone.Invoke(row, null);
                r.Motions = row.Motions.Select(m =>
                {
                    var c = (SkillMotion)clone.Invoke(m, null);
                    c.MotionEffect = c.EndEffect = c.LoopKeepEffect = c.LoopEndEffect = c.LoopEffect = c.SplashInvokeEffect = c.SplashEndEffect = c.SplashDurationCastEffect = null;
                    c.TagEffects = null; c.HitEffects = new(); c.AttackEffects = Array.Empty<string>();
                    return c;
                }).ToList();
                levels.Add(r);
            }
            object copy = clone.Invoke(skill, null);
            copy.GetType().GetField("<Levels>k__BackingField", Private).SetValue(copy, levels);
            to[id] = copy;
        }
        return t;
    }

    V3 Place(int i)
    {
        // two rings round the bosses
        float a = i * 2.399f, r = 330 + i % 3 * 110;
        return new V3(MathF.Cos(a) * r, MathF.Sin(a) * r * 0.8f, 0);
    }
    static Vector3 BossAt(int b) => new(b == Bean ? -120 : 200, 0, b == Bean ? -120 : 40);

    async Task Case(int n)
    {
        players = n;
        screen.AddChild(field = new FieldStub(packs));
        var region = new World.RegionSkills(packs, builder) { Name = (string)typeof(RemoteLayer).GetField("RegionSkillsName", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(null)?.ToString() ?? "RegionSkills" };
        field.AddChild(region);
        layer = new RemoteLayer(field, builder, Self) { ItemExists = _ => true };
        layer.Tracker.Entered(Self);
        layer.Numbered = (_, _, _) => { };
        layer.OwnPosition = () => V3.Zero;
        layer.PetAdded = _ => { };
        combat = (CombatLayer)typeof(RemoteLayer).GetField("combat", Private).GetValue(layer);
        var npcs = new NpcTable(packs);
        int[] bossIds = { 23000101, npcs.Find(23000400) != null ? 23000400 : 23000101 };
        casts = Enumerable.Range(0, 11).Select(j => Motions(real.Ids.Where(id => id / 100000 == 101 + j).OrderBy(id => id), 8)).Where(l => l.Count > 0).ToArray();
        bossCasts = bossIds.Select(b => Motions(npcs.Find(b).SkillIds.OrderBy(id => id), 12)).ToArray();
        bare = Bare();
        GD.Print(F($"fight [{n}] casts: {casts.Length} jobs, {casts.Sum(c => c.Count)} motions, {casts.SelectMany(c => c).SelectMany(c => Files(c.M)).Distinct().Count()} effect files; bosses {string.Join(" ", bossIds)}: {string.Join(" ", bossCasts.Select(c => c.Count))} motions, {bossCasts.SelectMany(c => c).SelectMany(c => Files(c.M)).Distinct().Count()} files; hit throttle {throttled}"));
        for (int b = 0; b < 2; b++)
            layer.Tracker.Events.Enqueue(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = Bean + b, NpcId = bossIds[b], Position = new V3(BossAt(Bean + b).X, -BossAt(Bean + b).Z, 0) }));
        for (int i = 0; i < n; i++)
        {
            var u = new FieldAddUser
            {
                ObjectId = 200 + i, Position = Place(i), Title = 0, Skin = new SkinColor(new Rgba(190, 215, 250, 255), new Rgba(150, 180, 230, 255)),
                User = new UserBlock { Name = "Player" + i, CharacterId = 100000 + i, Gender = (byte)(i % 2), Job = 10, JobCode = 10, Level = 50, GuildName = "", Motto = "", Picture = "" },
            };
            for (int k = 0; k < 3; k++) u.Stats[k] = (1000, 100, 100, 100, 100);
            layer.Tracker.AddUser(new UserAddedEvent(0, u, false));
        }
        for (int i = 0; i < 1500 && (layer.UserCount < n || layer.HeldUsers > 0); i++) await Step(false);
        for (int i = 0; i < 900 && layer.Bakes is { Settled: false }; i++) await Step(false);
        if (layer.UserCount < n) fails.Add($"{layer.UserCount} of {n} players came in");
        await Measure($"{n}");
        field.QueueFree();
        for (int i = 0; i < 10; i++) await Step(false);
    }

    long last;
    async Task Step(bool fight)
    {
        tick++;
        if (fight) Fight();
        await Frame();
        if (mode == 8) Walk(screen, n => { if (n is EffectInstance fx) EachMesh(fx, (g, clear) => { if (clear) { if (layers.TryAdd(g, g.Layers)) g.Layers = 0; } else if (layers.Remove(g, out uint l)) g.Layers = l; }); });
        RenderingServer.ForceDraw(false, 1.0 / 60);
        // at most 60 frames a second (--fixed-fps has no cap): past the GPU's rate the driver spins until a frame is done
        double left = 1000.0 / 60 - Stopwatch.GetElapsedTime(last).TotalMilliseconds;
        if (left > 1) System.Threading.Thread.Sleep((int)left);
        last = Stopwatch.GetTimestamp();
    }

    void Fight()
    {
        for (int i = 0; i < players; i++)
        {
            if ((tick + i * 17) % CastEvery != 0) continue;
            var list = casts[i % casts.Length];
            var (skill, motion, m) = list[castAt[i]++ % list.Count];
            var at = Place(i);
            int boss = Bean + i % 2;
            var to = BossAt(boss);
            var dir = V3.Normalize(new V3(to.X - at.X, -to.Z - at.Y, 0));
            float yaw = MathF.Atan2(dir.X, -dir.Y) * 180 / MathF.PI;
            var short3 = new Vector3S((short)at.X, (short)at.Y, (short)at.Z);
            // back to its place first: some motions dash
            layer.Tracker.Events.Enqueue(new UserMovedEvent(0, 200 + i, false, at, yaw, new StateSync { State = 1, SubState = 0, Position = short3, Rotation = (short)(yaw * 10), Rotation2 = (short)(yaw * 10), SyncNumber = 0x7fffffff }));
            layer.Tracker.Events.Enqueue(new SkillUsedEvent(0, new SkillUse(++cast, 0, 200 + i, skill, 1, (byte)motion, short3, dir, new V3(0, 0, yaw), 1f, false, false, 0, null)));
            foreach (var f in m.HitEffects) hits.Add((tick + HitAfter, f, boss, false));
        }
        for (int b = 0; b < 2; b++)
        {
            if (bossCasts[b].Count == 0 || (tick + b * 70) % BossEvery != 0) continue;
            var (skill, motion, m) = bossCasts[b][castAt[60 + b]++ % bossCasts[b].Count];
            var at = BossAt(Bean + b);
            layer.Tracker.Events.Enqueue(new SkillUsedEvent(0, new SkillUse(++cast, 0, Bean + b, skill, 1, (byte)motion, new Vector3S((short)at.X, (short)-at.Z, 0), new V3(0, -1, 0), default, 1f, false, false, 0, null)));
            foreach (var f in m.HitEffects) for (int k = 0; k < 3; k++) hits.Add((tick + HitAfter * 2, f, 200 + (b + k * 2) % players, true));
        }
        uint now = (uint)(tick * 1000L / 60);
        for (int i = hits.Count - 1; i >= 0; i--)
        {
            var h = hits[i];
            if (h.Due > tick) continue;
            hits.RemoveAt(i);
            if (mode == 1 || throttled && !throttle.TryPlay(h.Boss, h.File, now)) continue;
            var at = h.Npc ? new Vector3(Place(h.Boss - 200).X, 80, -Place(h.Boss - 200).Y) : BossAt(h.Boss) + new Vector3(0, 150, 0);
            combat.PlayEffect(h.File, at, 0f, h.Npc ? 6 : 3);
            played++;
        }
    }

    // ---- kinds ----

    static readonly FieldInfo groundField = typeof(EffectInstance).GetField("onGround", Private);

    /// <summary>0 quads, 1 mesh particles, 2 meshes, 3 what an effect laid on the ground draws, 4 trails, 5 glow twins; -1 no effect's.</summary>
    static int KindOf(Node n)
    {
        if (n is SwooshEffect) return 4;
        if (n is not GeometryInstance3D g) return -1;
        EffectInstance fx = null;
        for (var p = n.GetParent(); p != null; p = p.GetParent()) if (p is EffectInstance e) { fx = e; break; }
        if (fx == null) return -1;
        if (g.HasMeta(FxGlow) || (g.Layers & GlowPass.Bit) != 0 && (g.Layers & 1) == 0) return 5;
        if ((bool)groundField.GetValue(fx)) return 3;
        if (n is MultiMeshInstance3D) return 0;
        return IsClone(n, fx) ? 1 : 2;
    }
    static readonly StringName FxGlow = "fx_glow";

    static readonly FieldInfo meshesField = typeof(EffectInstance).GetField("meshes", Private);
    static FieldInfo nodeField;
    /// <summary>A mesh that is none of the effect's own list is a mesh particle's copy.</summary>
    static bool IsClone(Node n, EffectInstance fx)
    {
        foreach (var ms in (System.Collections.IEnumerable)meshesField.GetValue(fx))
        {
            nodeField ??= ms.GetType().GetField("Node", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (ReferenceEquals(nodeField.GetValue(ms), n)) return false;
        }
        return true;
    }

    static FieldInfo alphaField, hoField;
    static FieldInfo matField;
    static readonly Dictionary<ulong, bool> plainBlend = new();
    /// <summary>
    /// Whether a mesh of this material shows nothing at alpha 0: not one whose opacity is its vertex colours', whose blend takes
    /// the colour without the alpha, or that writes depth.
    /// </summary>
    static bool ClearAtZero(ShaderMaterial m)
    {
        if (plainBlend.TryGetValue(m.GetInstanceId(), out bool known)) return known;
        string code = m.Shader.Code;
        return plainBlend[m.GetInstanceId()] = !code.Contains("blend_premul_alpha") && !code.Contains("depth_draw_always") && !m.GetShaderParameter("vc_opacity").AsBool();
    }

    /// <summary>
    /// Each of the effect's own shown meshes, and whether it is clear: alpha 0 and nothing drawn at that alpha (a standard
    /// material's; an _HO technique's counts as drawn).
    /// </summary>
    static void EachMesh(EffectInstance fx, Action<GeometryInstance3D, bool> f)
    {
        foreach (var ms in (System.Collections.IEnumerable)meshesField.GetValue(fx))
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            nodeField ??= ms.GetType().GetField("Node", any); alphaField ??= ms.GetType().GetField("LastAlpha", any); hoField ??= ms.GetType().GetField("Ho", any); matField ??= ms.GetType().GetField("Mat", any);
            if (nodeField.GetValue(ms) is MeshInstance3D g && g.IsVisibleInTree()) f(g, hoField.GetValue(ms) == null && (float)alphaField.GetValue(ms) <= 0.002f && ClearAtZero((ShaderMaterial)matField.GetValue(ms)));
        }
    }

    readonly Dictionary<GeometryInstance3D, uint> layers = new();
    void OnAdded(Node n)
    {
        if (n is GeometryInstance3D g && !layers.ContainsKey(g) && KindOf(n) == mode - 2) { layers[g] = g.Layers; g.Layers = 0; }
    }
    void Walk(Node n, Action<Node> f)
    {
        f(n);
        for (int i = 0, k = n.GetChildCount(true); i < k; i++) Walk(n.GetChild(i, true), f);
    }

    void SetMode(int m)
    {
        if (mode >= 2) { if (mode < 8) GetTree().NodeAdded -= OnAdded; foreach (var (g, l) in layers) if (IsInstanceValid(g)) g.Layers = l; layers.Clear(); }
        mode = m;
        typeof(RemoteLayer).GetField("skillMotions", Private).SetValue(layer, m == 1 ? bare : real);
        tick = 0; hits.Clear(); Array.Clear(castAt);
        throttle = new HitEffectThrottle();
        if (m is >= 2 and < 8) { GetTree().NodeAdded += OnAdded; Walk(screen, OnAdded); }
    }

    /// <summary>The bodies' own meshes are not drawn (the effects hang on their bones, so the nodes stay).</summary>
    void HideBodies()
    {
        for (int i = 0; i < players; i++) if (layer.NodeOf(200 + i) is { } b) Walk(b, HideBody);
        for (int b = 0; b < 2; b++) if (layer.NodeOf(Bean + b) is { } r) Walk(r, HideBody);
    }
    void HideBody(Node n) { if (n is GeometryInstance3D g && KindOf(n) < 0 && hidden.Add(g)) g.Layers = 0; }

    /// <summary>At <paramref name="shots"/> stopped moments of the fight: the picture with every mesh, without the clear ones, and with every one again.</summary>
    async Task Pixels(string name, int shots)
    {
        byte[] Draw()
        {
            RenderingServer.ForceDraw(false, 0);
            using var img = screen.GetTexture().GetImage();
            img.Convert(Image.Format.Rgba8);
            return img.GetData();
        }
        // meshes of one depth change their order between two draws: a state is drawn eight times, every mesh switched off and then
        // on again in a random order before each, and a pixel counts when its values in the one state all lie more than 8 from
        // those in the other
        var random = new Random(1);
        (byte[] Lo, byte[] Hi) Range(List<(GeometryInstance3D G, uint L)> on, List<(GeometryInstance3D G, uint L)> off)
        {
            byte[] lo = null, hi = null;
            foreach (var (g, _) in off) g.Layers = 0;
            for (int k = 0; k < 8; k++)
            {
                foreach (var (g, _) in on) g.Layers = 0;
                Draw();
                foreach (var (g, l) in on.OrderBy(_ => random.Next())) g.Layers = l;
                var a = Draw();
                if (k == 0) { lo = a; hi = (byte[])a.Clone(); continue; }
                for (int i = 0; i < a.Length; i++) { if (a[i] < lo[i]) lo[i] = a[i]; if (a[i] > hi[i]) hi[i] = a[i]; }
            }
            foreach (var (g, l) in off) g.Layers = l;
            return (lo, hi);
        }
        (int, int) Apart((byte[] Lo, byte[] Hi) a, (byte[] Lo, byte[] Hi) b)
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
        for (int s = 0; s < shots; s++)
        {
            for (int i = 0; i < 37; i++) await Step(true);
            var off = new List<(GeometryInstance3D, uint)>(); var some = new List<(GeometryInstance3D, uint)>();
            int shown = 0;
            Walk(screen, n => { if (n is EffectInstance fx) EachMesh(fx, (g, c) => { shown++; if (c) off.Add((g, g.Layers)); else some.Add((g, g.Layers)); }); });
            var none = new List<(GeometryInstance3D, uint)>(); var both = off.Concat(some).ToList();
            var all = Range(both, none); var again = Range(both, none); var without = Range(some, off); var control = Range(off, some);
            var (n1, m1) = Apart(all, without); var (n2, m2) = Apart(all, again); var (n3, m3) = Apart(all, control);
            GD.Print(F($"fight [{name}] pixels {s}: {shown} meshes, {off.Count} clear; without them {n1} pixels differ (most {m1}), drawn again {n2} ({m2}), without the {some.Count} others {n3} ({m3})"));
        }
    }

    async Task Measure(string name)
    {
        SetMode(0);
        for (int i = 0; i < 600; i++) await Step(true);   // every motion once: the first plays are the first load check's
        HideBodies();
        if (Num("MS2_FIGHT_PIXELS", 0) is > 0 and var shots) { await Pixels(name, shots); return; }
        int rounds = Num("MS2_FIGHT_ROUNDS", 5);
        var runs = Modes.Select(_ => new List<CpuClock>()).ToArray();
        double own = 0, keys = 0, ownBytes = 0, steps = 0, starts = 0, liveFx = 0, nodesLive = 0, hitsPlayed = 0; int samples = 0, ownFrames = 0, noneLive = 0;
        var kinds = new double[6]; var shownKinds = new double[6]; double particles = 0, lights = 0, clear = 0, shownMeshes = 0; var draws = new double[Modes.Length, 3];
        for (int r = 0; r < rounds; r++)
            for (int m = 0; m < Modes.Length; m++)
            {
                SetMode(m);
                for (int i = 0; i < 300; i++) await Step(true);
                HideBodies();
                if (m == 1) Walk(screen, n => { if (n is EffectInstance) noneLive++; });
                long pb = combat.Pool?.Built ?? 0, pr = combat.Pool?.Reused ?? 0; int p0 = played;
                EffectInstance.CountTicks = EffectInstance.CountBytes = EffectInstance.CountInstances = 0; EffectInstance.Count = m == 0;
                long k0 = EffectInstance.KeyTicks;
                double gpu = 0;
                var k = new CpuClock();
                for (; k.Frames < Window; k.Frames++) await Step(true);
                runs[m].Add(k.End());
                EffectInstance.Count = false;
                if (m == 0)
                {
                    ownFrames += Window;
                    own += EffectInstance.CountTicks * 1000.0 / Stopwatch.Frequency; ownBytes += EffectInstance.CountBytes; steps += EffectInstance.CountInstances;
                    keys += (EffectInstance.KeyTicks - k0) * 1000.0 / Stopwatch.Frequency;
                    starts += (combat.Pool?.Built ?? 0) - pb + (combat.Pool?.Reused ?? 0) - pr; hitsPlayed += played - p0;
                }
                // outside the window: reading the GPU time waits for the render thread
                for (int i = 0; i < 120; i++)
                {
                    await Step(true);
                    gpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(view) / 120;
                    for (int d = 0; d < 3; d++) draws[m, d] += RenderingServer.ViewportGetRenderInfo(view, RenderingServer.ViewportRenderInfoType.Visible, (RenderingServer.ViewportRenderInfo)d) / 120.0 / rounds;
                    if (m != 0 || i % 15 != 0) continue;
                    samples++;
                    Walk(screen, n =>
                    {
                        if (n is EffectInstance fx) { liveFx++; nodesLive += Count(fx); EachMesh(fx, (_, c) => { shownMeshes++; if (c) clear++; }); }
                        int kind = KindOf(n);
                        if (kind < 0) return;
                        kinds[kind]++;
                        var g = (GeometryInstance3D)n;
                        if (g.IsVisibleInTree() && (g is not MultiMeshInstance3D mm || mm.Multimesh.VisibleInstanceCount != 0)) shownKinds[kind]++;
                        if (g is MultiMeshInstance3D { Multimesh: { } mu }) particles += Math.Max(0, mu.VisibleInstanceCount);
                    });
                    lights += LiveLights();
                }
                k.GpuMs = gpu;
            }
        SetMode(0);
        if (cast == 0 || played == 0) fails.Add($"{cast} casts, {played} hits played");
        GD.Print(F($"fight [{name}] {layer.CastsPlayed} player casts played of {cast}, {hitsPlayed / ownFrames * 60:F1} hit effects/s, {starts / ownFrames * 60:F1} pooled effect starts/s; live {liveFx / samples:F0} effects of {nodesLive / samples:F0} nodes, {particles / samples:F0} particles, {lights / samples:F1} lights; left in \"no effects\" {noneLive / Math.Max(1, rounds)}"));
        GD.Print(F($"fight [{name}] nodes (drawn): ") + string.Join(", ", Enumerable.Range(0, 6).Select(i => F($"{Modes[i + 2][8..]} {kinds[i] / samples:F0} ({shownKinds[i] / samples:F0})"))));
        GD.Print(F($"fight [{name}] {shownMeshes / samples:F0} shown meshes of the effects' own, {clear / samples:F0} of them with alpha 0"));
        GD.Print(F($"fight [{name}] effects' own step {own / ownFrames:F3} ms wall, {steps / ownFrames:F0} steps, {ownBytes / ownFrames:F0} B a frame; alpha keys {keys / ownFrames:F3} ms"));
        for (int m = 0; m < Modes.Length && rounds > 0; m++)
        {
            double D(Func<CpuClock, double> of) => CpuClock.Med(Enumerable.Range(0, rounds).Select(i => runs[0][i]), of) - CpuClock.Med(runs[m], of);
            double Lo(Func<CpuClock, double> of) => runs[m].Min(of); double Hi(Func<CpuClock, double> of) => runs[m].Max(of);
            GD.Print(F($"fight [{name}] {Modes[m]}: main {CpuClock.Med(runs[m], k => k.MainMs):F3} ({Lo(k => k.MainMs):F2}-{Hi(k => k.MainMs):F2}) render {CpuClock.Med(runs[m], k => k.RenderMs):F3} ({Lo(k => k.RenderMs):F2}-{Hi(k => k.RenderMs):F2}) other {CpuClock.Med(runs[m], k => k.OtherMs):F3} gpu {CpuClock.Med(runs[m], k => k.GpuMs):F3} ({Lo(k => k.GpuMs):F2}-{Hi(k => k.GpuMs):F2}) ms, {CpuClock.Med(runs[m], k => k.Bytes):F0} B; {draws[m, 0]:F0} objects {draws[m, 1]:F0} primitives {draws[m, 2]:F0} calls; less than all: main {D(k => k.MainMs):F3} render {D(k => k.RenderMs):F3} gpu {D(k => k.GpuMs):F3}, load {CpuClock.Load()}"));
        }
        if (Env("MS2_FIGHT_SHOT", "") is { Length: > 0 } shot)
        {
            for (int i = 0; i < 20; i++) await Step(true);
            using var img = screen.GetTexture().GetImage();
            img.SavePng($"{shot}-{name}.png");
        }
        int hold = Num("MS2_FIGHT_HOLD", 0);
        if (hold <= 0) return;
        GD.Print(F($"crowd HOLD fight-{name} {System.Environment.ProcessId} {CpuClock.RenderTid} {hold}"));
        int frames = 0;
        for (long t0 = Stopwatch.GetTimestamp(); Stopwatch.GetElapsedTime(t0).TotalSeconds < hold; frames++) await Step(true);
        GD.Print(F($"crowd HELD fight-{name} {frames} frames in {hold} s"));
    }

    static int Count(Node n) { int c = 1; for (int i = 0, k = n.GetChildCount(true); i < k; i++) c += Count(n.GetChild(i, true)); return c; }
    static readonly FieldInfo lightsField = typeof(CombatLayer).GetField("lights", Private);
    int LiveLights() => ((System.Collections.ICollection)lightsField.GetValue(combat)).Count;
}
