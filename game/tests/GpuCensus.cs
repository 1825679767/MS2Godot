// The GPU/CPU census (tools/perfgate/census.sh): one case per run on the offline field (the hud's --field argument), no
// server. MS2_CENSUS=<case> turns it on: the setup screen goes on to the hud, not the game flow (SetupScreen.Continue), and
// HudScene._EnterTree calls Init; nothing happens without it. The case comes from:
//   MS2_CENSUS_NPCS=id:count,...  npcs in a grid in front of the PC (away from the camera), cycling their Attack/Skill sequences
//   MS2_CENSUS_ENTER=file         players entering and leaving one at a time (GpuCensus.Enter.cs)
//   MS2_CENSUS_WALK=1             the PC walks a fixed square
//   MS2_CENSUS_FX=n               n skill effects near the PC on a loop
//   MS2_CENSUS_GLOW_AB=1          effect glow lights (path tracing, option on) shown and hidden in turns per window
//   MS2_CENSUS_FAR_AB=1           the far update gate (OffscreenAnimation.SkipFar) on and off in turns per window
//   MS2_CENSUS_REMOTES=n          n other players (the PC's offline look) through a RemoteLayer, each walking a circle round
//                                 the PC (a walk record every 6 frames) with a normal attack cast every 120 (the perf gate's
//                                 remotes traffic), on the ground below each point (a downward ray per walk step, cast at
//                                 spawn; a fixed height walks them through the terrain, which a server never sends)
//   MS2_CENSUS_RADIUS=r           the remotes' circles' smallest radius (default 250; the five circles are r..r+400)
//   MS2_CENSUS_WEAR=id:SLOT,...   items the remotes wear over their look, each in place of that slot's (11800015:MT a cape,
//                                 10200055:HR a pony hair: chain items for the ShowPhysx A/B); every window then prints a
//                                 census-chain line (the chain swings under the remotes, their runs, ms and managed bytes a frame)
//   MS2_CENSUS_CROWD=1            the remotes are a town crowd: both genders, every job in turn, each in its job's starter
//                                 look (every third one of the PC's gender in the PC's own look); a third of them stand idle,
//                                 a third walk and cast as above, a third stand and play an emotion every 4 s (the emotion
//                                 skills of the skill table in turn)
//   MS2_CENSUS_ANIM=full|manual|off  the remotes' animation players: as the game runs them (full); advanced by the census
//                                 itself under a stopwatch, the same work in another place (manual: the summary's anim_ms);
//                                 stopped at their pose (off: no sampling and no skin updates, the floor)
//   MS2_CENSUS_POS=x,y,z          the PC's place (field coordinates)
//   MS2_CENSUS_STEP / _NEAR       the npc grid's spacing and distance
//   MS2_CENSUS_WARM / _FRAMES     frames before measuring (900) and measured frames (1200)
//   MS2_CENSUS_SHOT=file.png      a screenshot at the end
//   MS2_CENSUS_SHOTS=n,...        also one at each of these measured frames (file-<n>.png; with --fixed-fps the same
//                                 moments in two runs: a same-camera compare of two builds or settings)
//   MS2_CENSUS_MSAA=2|4|8         the root viewport's multisampling (with MS2_SCREEN_AA the screen aa pass too): the FSR interaction shots
//   MS2_CENSUS_PASSES=outline,glow  boxes in front of the PC drawn through the field's outline mask and glow target (a same-camera
//                                 look at those passes under the FSR 3D scale: the effect widths stay the same in window pixels)
//   MS2_CENSUS_BAKE_CHECK=1       the baked remotes' bones against their clips sampled at the AnimationPlayer's time (census-bake-check; FAIL and exit 1 on too few frames, a frame over the tolerance or a swap over 8 ms)
//   MS2_CENSUS_HITS=n             n hits a frame by the PC on the npcs in turn, through the hud's damage text
//   MS2_CENSUS_HIT_GRADE=g        their grade (default 1, critical; 0 normal)
//                                 (DamageText.OnNpc, as a skill damage record shows them); the summary adds the hits' own
//                                 time and managed bytes per hit over the measured frames
// Prints "census <case> w<k> ..." per 120 frames, then "census-summary <case> key value ..." (frame, render, the process span
// and on Linux the main thread's user/kernel split from /proc/thread-self), "census-device" and "census-vis", then quits.
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

public sealed partial class GpuCensus : Node
{
    bool chainAb;
    long chainRuns, chainTicks, chainBytes;
    static string Env(string k, string d = "") => System.Environment.GetEnvironmentVariable(k) is { Length: > 0 } v ? v : d;
    static int EnvI(string k, int d) => int.TryParse(Env(k), out var v) ? v : d;

    /// <summary>MS2_CENSUS is set: the setup screen goes on to the offline field, not the game flow.</summary>
    public static bool Active => Env("MS2_CENSUS").Length > 0;

    /// <summary>With MS2_CENSUS set: adds the census to the field once it is built.</summary>
    public static void Init()
    {
        if (!Active || hooked) return;
        hooked = true;
        RendererSettings.ApplyFsr();   // the census scene skips the game flow's renderer startup: only the 3D scale (MS2_FSR) is applied
        GD.Print($"census-fsr {Settings.Fsr}");
        if (Env("MS2_CENSUS_MSAA").Length > 0 || Settings.ScreenAa != Viewport.ScreenSpaceAAEnum.Disabled)   // the options' multisampling and the screen aa pass, as the game flow sets them
        {
            var root = (Engine.GetMainLoop() as SceneTree)?.Root;
            if (root != null)
            {
                root.Msaa3D = Env("MS2_CENSUS_MSAA") switch { "2" => Viewport.Msaa.Msaa2X, "4" => Viewport.Msaa.Msaa4X, "8" => Viewport.Msaa.Msaa8X, _ => Viewport.Msaa.Disabled };
                root.ScreenSpaceAA = Settings.ScreenAa;
                GD.Print($"census-aa msaa {root.Msaa3D} screen_aa {root.ScreenSpaceAA}");
            }
        }
        Field.Built += (f, b) => { if (f.GetNodeOrNull<GpuCensus>(nameof(GpuCensus)) == null) f.AddChild(new GpuCensus { Name = nameof(GpuCensus), field = f }); };
    }
    static bool hooked;

    Field field;
    World.OffscreenAnimation anims;
    Player player;
    NpcLayer npcs;
    RenderProbe probe;
    // the shimmer target's own render time (a viewport of its own, not in the field viewport's time): summed only on the
    // frames it is drawn, averaged over every measured frame
    ShimmerPass shimmer;
    double shimmerGpu;
    int shimmerFrames;
    // MS2_CENSUS_GLOW_AB=1: the path tracer's effect glow lights shown and hidden in turns, one window each
    readonly bool glowAb = Env("MS2_CENSUS_GLOW_AB") == "1";
    // MS2_CENSUS_FAR_AB=1: the far update gate on and off in turns, one window each (an A/B under the same load)
    readonly bool farAb = Env("MS2_CENSUS_FAR_AB") == "1";
    readonly List<int> ids = new();
    readonly Dictionary<int, int[]> skillSeqs = new();
    readonly Dictionary<int, (Vector3S pos, short rot)> placed = new();
    EffectInstance[] pending; int npending;
    int frame, warm, frames, walkFrame;
    GlueProbe glue;
    RemoteLayer remotes;
    System.Numerics.Vector3 remoteHome;
    float[] remoteGround;
    int remoteSteps;
    int remoteSkill, remoteCast, remoteFrame, remoteCount;
    const int RemoteBase = 0x10000;
    const int SpawnAt = 120, Win = 120;
    bool walk, crowd;
    string animMode = "full";
    AnimationPlayer[] remoteAnims = Array.Empty<AnimationPlayer>();
    int[] emotions = Array.Empty<int>();
    int[] crowdGroup = Array.Empty<int>();
    // per measured frame: the frame's delta, the manual advance, the deferred flush (the skeletons' skin updates: the census
    // runs last in the process order, so its deferred stamp runs after every skeleton's NOTIFICATION_UPDATE_SKELETON)
    readonly List<double> frameList = new(), animList = new(), flushList = new();
    double animTick, flushFrom;
    int gc0, gc1, gc2; long gcBytes;
    /// <summary>The deferred stamp's end of the flush; set by <see cref="FlushEnd"/>.</summary>
    void FlushEnd() { if (flushFrom > 0) flushList.Add((System.Diagnostics.Stopwatch.GetTimestamp() - flushFrom) * 1000.0 / System.Diagnostics.Stopwatch.Frequency); flushFrom = 0; }
    double ms, maxMs, procMs, physMs, spanMs, pspanMs; int pticks;
    /// <summary>Runs first in the process and physics orders; the census runs last, so last minus first is the node process span.</summary>
    sealed partial class Stamp : Node
    {
        public long T, PT;
        public override void _Ready() { ProcessPriority = int.MinValue; ProcessPhysicsPriority = int.MinValue; }
        public override void _Process(double d) => T = System.Diagnostics.Stopwatch.GetTimestamp();
        public override void _PhysicsProcess(double d) => PT = System.Diagnostics.Stopwatch.GetTimestamp();
    }
    Stamp stamp;
    long wall, start;
    readonly List<double[]> rows = new();
    string name;
    const double Hold = 1.5;
    double clock, sampleUs; int sampled;
    ThreadTimes t0;
    Ms2Godot.Ui.DamageText damage;
    int hits, hitNext, hitGrade;
    long hitTicks, hitBytes, hitCount;
    readonly HashSet<int> shots = new();

    public override void _Ready()
    {
        name = Env("MS2_CENSUS");
        walk = Env("MS2_CENSUS_WALK") == "1";
        crowd = Env("MS2_CENSUS_CROWD") == "1";
        animMode = Env("MS2_CENSUS_ANIM", "full");
        warm = EnvI("MS2_CENSUS_WARM", 900);
        frames = EnvI("MS2_CENSUS_FRAMES", 1200);
        hits = EnvI("MS2_CENSUS_HITS", 0);
        hitGrade = EnvI("MS2_CENSUS_HIT_GRADE", 1);
        RemoteBakes.Check = Env("MS2_CENSUS_BAKE_CHECK") == "1";
        foreach (var f in Env("MS2_CENSUS_SHOTS").Split(',', StringSplitOptions.RemoveEmptyEntries)) shots.Add(int.Parse(f));
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        ProcessPriority = int.MaxValue; ProcessPhysicsPriority = int.MaxValue;
        stamp = new Stamp(); field.CallDeferred(Node.MethodName.AddChild, stamp);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (probe == null || stamp.PT == 0) return;
        pspanMs += System.Diagnostics.Stopwatch.GetElapsedTime(stamp.PT).TotalMilliseconds; pticks++;
    }

    static IEnumerable<T> Under<T>(Node n) where T : Node
    {
        if (n is T t) yield return t;
        for (int i = 0; i < n.GetChildCount(); i++) foreach (var c in Under<T>(n.GetChild(i))) yield return c;
    }

    /// <summary>MS2_CENSUS_PASSES: a grey box on the main layer with a copy on the outline layer (flat red, the mask the outline pass draws) and
    /// one with a bright copy on the glow layer, each in front of the PC; the outline mask is switched on.</summary>
    void SpawnPassBoxes(Vector3 at, Vector3 fwd, Vector3 right)
    {
        var want = Env("MS2_CENSUS_PASSES").Split(',');
        var mesh = new BoxMesh { Size = new Vector3(60, 120, 60) };
        void Box(Vector3 p, uint layer, Color c, bool unshaded)
        {
            var mi = new MeshInstance3D { Mesh = mesh, Layers = layer, GlobalTransform = new Transform3D(Basis.Identity, p), MaterialOverride = new StandardMaterial3D { AlbedoColor = c, ShadingMode = unshaded ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel } };
            field.AddChild(mi);
        }
        var base3 = at + fwd * 260 + Vector3.Up * 60;
        if (Array.IndexOf(want, "outline") >= 0)
        {
            var p = base3 - right * 90;
            Box(p, 1, new Color(0.5f, 0.5f, 0.55f), false);
            Box(p, OutlinePass.Bit, new Color(1, 0, 0), true);
            Under<OutlinePass>(field).FirstOrDefault()?.SetActive(true);
        }
        if (Array.IndexOf(want, "glow") >= 0)
        {
            var p = base3 + right * 90;
            Box(p, 1, new Color(0.5f, 0.5f, 0.55f), false);
            Box(p, GlowPass.Bit, new Color(2, 1.6f, 0.8f), true);
        }
        GD.Print($"census-passes {Env("MS2_CENSUS_PASSES")} at {base3}");
    }

    void Spawn()
    {
        player = Under<Player>(field).FirstOrDefault();
        if (Env("MS2_CENSUS_POS").Split(',') is { Length: 3 } gp && player != null)
            player.GlobalPosition = new Vector3(float.Parse(gp[0], System.Globalization.CultureInfo.InvariantCulture), float.Parse(gp[2], System.Globalization.CultureInfo.InvariantCulture),
                                                -float.Parse(gp[1], System.Globalization.CultureInfo.InvariantCulture));
        var packs = field.Packs;
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        var builder = new ModelBuilder(spec, packs);
        Vector3 at = player?.GlobalPosition ?? Vector3.Zero;
        var cam = GetViewport().GetCamera3D();
        Vector3 fwd = cam == null ? new Vector3(0, 0, -1) : -cam.GlobalBasis.Z; fwd.Y = 0; fwd = fwd.LengthSquared() < 1 ? new Vector3(0, 0, -1) : fwd.Normalized();
        Vector3 right = fwd.Cross(Vector3.Up).Normalized();
        float yawDeg = Mathf.RadToDeg(Mathf.Atan2(-fwd.X, -fwd.Z));
        if (player != null) { player.ScriptDriven = true; player.Input2 = Vector2.Zero; }
        var spawn = Env("MS2_CENSUS_NPCS");
        float step = EnvI("MS2_CENSUS_STEP", 220), near = EnvI("MS2_CENSUS_NEAR", 300);
        if (spawn.Length > 0)
        {
            npcs = new NpcLayer(packs, builder, World.FieldContents.Npcs(packs), field);
            var list = new List<int>();
            foreach (var part in spawn.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split(':');
                int c = kv.Length > 1 ? int.Parse(kv[1]) : 1;
                for (int i = 0; i < c; i++) list.Add(int.Parse(kv[0]));
            }
            int cols = (int)Math.Ceiling(Math.Sqrt(list.Count));
            for (int k = 0; k < list.Count; k++)
            {
                int oid = 1000 + k;
                var g = at + right * ((k % cols - (cols - 1) * 0.5f) * step) + fwd * (near + k / cols * step);
                npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = oid, NpcId = list[k] }));
                var pos = new Vector3S((short)g.X, (short)(-g.Z), (short)at.Y); short rot = (short)(yawDeg + 180);
                placed[oid] = (pos, rot);
                npcs.Move(new NpcMovedEvent(0, new NpcSync { ObjectId = oid, Flags = 1, Position = pos, RotationZ = rot, Sequence = -1, AnimSpeed = 1 }));
                ids.Add(oid);
                var names = new List<string>();
                npcs.SequenceId(oid, q => { names.Add(q); return false; });
                var sk = names.Where(q => q.StartsWith("Attack", StringComparison.OrdinalIgnoreCase) || q.StartsWith("Skill", StringComparison.OrdinalIgnoreCase))
                    .Select(q => npcs.SequenceId(oid, q)).Where(x => x >= 0).Distinct().ToArray();
                if (sk.Length == 0) sk = names.Where(q => q.StartsWith("Idle", StringComparison.OrdinalIgnoreCase)).Select(q => npcs.SequenceId(oid, q)).Take(1).ToArray();
                skillSeqs[oid] = sk;
            }
            GD.Print($"census {name}: npcs {list.Count} ({spawn}) at pc {at} fwd {fwd}");
        }
        if (hits > 0 && npcs != null) damage = Under<Ms2Godot.Ui.DamageText>(GetTree().Root).FirstOrDefault();
        if (hits > 0) GD.Print($"census {name}: {hits} critical hits a frame on {(damage == null ? "no damage text" : ids.Count + " npcs")}");
        if (Env("MS2_CENSUS_PASSES").Length > 0) SpawnPassBoxes(at, fwd, right);
        int nrem = EnvI("MS2_CENSUS_REMOTES", 0);
        if (nrem > 0) SpawnRemotes(nrem, builder, at);
        else if (Env("MS2_CENSUS_ENTER").Length > 0) SpawnEnter(builder, at);
        int nfx = EnvI("MS2_CENSUS_FX", 0);
        if (nfx > 0)
        {
            const string Archive = "Resource/Model/Effect";
            var fxb = new ModelBuilder(spec, packs) { TextureArchives = new[] { ModelBuilder.TextureArchive, Archive } };
            var nifs = Env("MS2_CENSUS_FX_NIFS", "ch/skill/berserker/eff_berserker_bloodslash_cast_01.nif,ch/skill/ranger/eff_ranger_eaglestrike_cast_01_a.nif").Split(',');
            pending = new EffectInstance[nfx];
            Action<EffectInstance> release = f => pending[npending++] = f;
            for (int k = 0; k < nfx; k++)
            {
                var sc = EffectScene.Load(NifFile.Load(spec, packs.Read(Archive, nifs[k % nifs.Length])));
                var f = new EffectInstance(sc, fxb, (float)sc.Duration, k + 1) { Position = at + fwd * (150 + k % 3 * 120) + right * ((k % 4 - 1.5f) * 150), Delay = k * 0.1f, Release = release, GlowLights = true };
                f.FileSpace = Transform3D.Identity;
                field.AddChild(f);
            }
        }
    }

    void SpawnRemotes(int count, ModelBuilder builder, Vector3 at)
    {
        var p = player;
        remotes = new RemoteLayer(field, builder, -1) { Viewer = () => p?.GlobalPosition ?? at };
        remoteSkill = Ms2.Ui.Skills.SkillCast.NormalAttackSkillId(null, Ms2.Ui.Skills.WeaponActionTable.Load(field.Packs), 0);
        remoteHome = new System.Numerics.Vector3(at.X, -at.Z, at.Y);
        remoteCount = count;
        Ground(count, at);
        var worn = Look.PlayerLook.OfflineWorn ?? Array.Empty<EquipItem>();
        int[] jobs = { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 };
        var wear = new List<EquipItem>();
        foreach (var w in Env("MS2_CENSUS_WEAR").Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (w.Split(':') is [var id, var slot] && int.TryParse(id, out int wid) && Enum.TryParse<EquipSlot>(slot, true, out var ws))
                wear.Add(new EquipItem { Id = wid, Slot = ws });
        chainAb = wear.Count > 0;
        crowdGroup = new int[count];
        if (crowd)
        {
            var skills = Ms2.Ui.GameTables.Shared(field.Packs, Ms2Godot.GameOptions.StringLanguage).Skills;
            emotions = skills.Skills.Values.Where(sd => sd.MainType == 0xe && !string.IsNullOrEmpty(sd.ParamStr)).OrderBy(sd => sd.Id)
                .GroupBy(sd => sd.ParamStr).Select(g => (int)g.First().Id).Take(16).ToArray();
            GD.Print($"census {name}: crowd emotions {string.Join(",", emotions)}");
        }
        for (int i = 0; i < count; i++)
        {
            int gender = Look.PlayerLook.OfflineGender, job = Look.PlayerLook.OfflineJob;
            IReadOnlyList<EquipItem> look = worn;
            if (crowd)
            {
                crowdGroup[i] = i % 3;
                gender = i % 2;
                job = jobs[i / 2 % jobs.Length];
                if (!(i % 3 == 0 && gender == Look.PlayerLook.OfflineGender)) look = Look.StarterLook.Build(field.Packs, gender, job).items;
            }
            else crowdGroup[i] = 1;
            if (wear.Count > 0) look = look.Where(e => !wear.Any(w => w.Slot == e.Slot)).Concat(wear.Select((w, k) => new EquipItem { Id = w.Id, Uid = 9100 + k, Slot = w.Slot })).ToList();
            var u = new FieldAddUser
            {
                ObjectId = RemoteBase + i,
                User = new UserBlock
                {
                    CharacterId = 0x70000000L + i, Name = "Remote" + i, Gender = (byte)gender, Level = 50,
                    JobCode = job, Job = job, GuildName = "", Motto = "", Picture = "",
                },
                Position = RemoteAt(i, count, 0), InBattle = i % 4 == 0, Picture = "",
            };
            for (int k = 0; k < 3; k++) u.Stats[k] = (k == 2 && i % 4 == 0 ? 700 : 1000, 100, 100, 100, 100);
            u.Equips.AddRange(look);
            remotes.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        }
        GD.Print($"census {name}: remotes {count} skill {remoteSkill} crowd {crowd} anim {animMode}");
    }

    /// <summary>Player <paramref name="i"/>'s point on its circle round the PC (radius 250..650) at walk step
    /// <paramref name="step"/>, at the ground's height there when <see cref="Ground"/> found one.</summary>
    System.Numerics.Vector3 RemoteAt(int i, int count, int step)
    {
        var p = Flat(i, count, step);
        float z = remoteGround != null && step < remoteSteps ? remoteGround[i * remoteSteps + step] : float.NaN;
        return float.IsNaN(z) ? p : new System.Numerics.Vector3(p.X, p.Y, z);
    }

    // MS2_CENSUS_RADIUS: the remotes' smallest circle (default 250; 2200 puts every one past the distant-update line)
    readonly float remoteRadius = EnvI("MS2_CENSUS_RADIUS", 250);

    System.Numerics.Vector3 Flat(int i, int count, int step)
    {
        float r = remoteRadius + i % 5 * 100, a = i * MathF.Tau / count + step * 60f / r;
        return remoteHome + new System.Numerics.Vector3(r * MathF.Cos(a), r * MathF.Sin(a), 0);
    }

    /// <summary>The ground's height below every remote's walk step of the run (a ray down from 2 m above the PC's height to
    /// 20 m below it; NaN where it hits nothing), cast once at spawn so the measured windows pay none of it.</summary>
    void Ground(int count, Vector3 at)
    {
        remoteSteps = (warm + frames) / 6 + 8;
        remoteGround = new float[count * remoteSteps];
        var space = field.GetWorld3D().DirectSpaceState;
        var ray = RayQuery.CastRay();
        int found = 0;
        for (int i = 0; i < count; i++)
            for (int s = 0; s < remoteSteps; s++)
            {
                var p = Flat(i, count, s);
                var hit = ray.Nearest(space, new Vector3(p.X, at.Y + 200, -p.Y), new Vector3(p.X, at.Y - 2000, -p.Y), default, uint.MaxValue);
                remoteGround[i * remoteSteps + s] = hit is { } h ? h.Position.Y : float.NaN;
                if (hit != null) found++;
            }
        GD.Print($"census {name}: remote ground {found} of {remoteGround.Length} steps");
    }

    void TickRemotes()
    {
        int f = remoteFrame++, count = remoteCount;
        var events = remotes.Tracker.Events;
        for (int i = 0; i < count; i++)
        {
            int id = RemoteBase + i, fi = f + i * 7;
            if (crowdGroup[i] == 0) continue;
            if (crowdGroup[i] == 2)
            {
                // a standing emotion every 4 s, the next of the table's each time
                if (fi % 240 == 0 && emotions.Length > 0)
                {
                    var p = RemoteAt(i, count, 0);
                    var rec = new StateSync
                    {
                        State = 0xb, Position = new Vector3S((short)p.X, (short)p.Y, (short)p.Z), Unknown1 = 2, SyncNumber = 0x7fffffff,
                        Flags = StateSync.Flag.Flag1, Flag1Value = emotions[(fi / 240 + i) % emotions.Length],
                    };
                    events.Enqueue(new UserMovedEvent(0, id, false, p, 0, rec));
                }
                continue;
            }
            if (fi % 6 == 0)
            {
                var p = RemoteAt(i, count, f / 6 + 1);
                var step = p - RemoteAt(i, count, f / 6);
                var d = System.Numerics.Vector2.Normalize(new(step.X, step.Y));
                float yaw = MathF.Atan2(d.Y, d.X) * 180 / MathF.PI;
                int ax = MathF.Abs(d.X) < 0.5f ? 1 : d.X > 0 ? 2 : 0, ay = MathF.Abs(d.Y) < 0.5f ? 2 : d.Y > 0 ? 3 : 1;
                var rec = new StateSync
                {
                    State = 2, SubState = 0x18, Position = new Vector3S((short)p.X, (short)p.Y, (short)p.Z), Rotation = (short)(yaw * 10), Rotation2 = (short)(yaw * 10),
                    Speed = new Vector3S(57, 90, 0), Unknown1 = 2, SyncNumber = 0x7fffffff, Animation = (byte)(ax + 4 * ay),
                };
                events.Enqueue(new UserMovedEvent(0, id, false, p, yaw, rec));
            }
            if (fi % 120 == 60 && remoteSkill != 0)
            {
                var p = RemoteAt(i, count, f / 6);
                events.Enqueue(new SkillUsedEvent(0, new SkillUse(++remoteCast, 0, id, remoteSkill, 1, 0,
                    new Vector3S((short)p.X, (short)p.Y, (short)p.Z), new System.Numerics.Vector3(1, 0, 0), default, 1f, false, false, 0, null)));
            }
        }
    }

    public override void _Process(double delta)
    {
        double span = stamp.T == 0 ? 0 : System.Diagnostics.Stopwatch.GetElapsedTime(stamp.T).TotalMilliseconds;
        frame++;
        if (frame == SpawnAt) Spawn();
        if (frame < SpawnAt) return;
        if (EnterMode) TickEnter();
        float dt = (float)delta;
        clock += dt;
        npcs?.Process(dt);
        for (int i = 0; i < npending; i++)
        {
            pending[i].Restart(0);
            // an effect that entered before the tracer lit the field joins its glow lights as it plays again
            EffectInstance.Glowing.Enter(pending[i]);
        }
        npending = 0;
        if (npcs != null)
            foreach (var oid in ids)
            {
                var sk = skillSeqs[oid];
                if (sk.Length == 0) continue;
                int idx = (int)((clock + oid * 0.37) / Hold);
                int prev = (int)((clock - dt + oid * 0.37) / Hold);
                if (idx == prev && frame != SpawnAt) continue;
                var (pos, rot) = placed[oid];
                npcs.Move(new NpcMovedEvent(0, new NpcSync { ObjectId = oid, Position = pos, RotationZ = rot, Sequence = (short)sk[idx % sk.Length], AnimSpeed = 1 }));
            }
        if (damage != null && ids.Count > 0)
        {
            bool measured = frame - SpawnAt - warm > 0;
            long b0 = GC.GetAllocatedBytesForCurrentThread(), t = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int h = 0; h < hits; h++)
            {
                int k = hitNext++;
                damage.OnNpc(npcs.Placed(ids[k % ids.Count]), 10000 + k * 7919 % 990000, hitGrade);
            }
            if (measured)
            {
                hitTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t;
                hitBytes += GC.GetAllocatedBytesForCurrentThread() - b0;
                hitCount += hits;
            }
        }
        if (remotes != null) TickRemotes();
        if (walk && player != null)
        {
            int f = walkFrame++;
            player.Input2 = (f / 60 % 4) switch { 0 => new Vector2(0, 1), 1 => new Vector2(1, 0), 2 => new Vector2(0, -1), _ => new Vector2(-1, 0) };
        }
        int n = frame - SpawnAt - warm;
        if (n == 0)
        {
            probe = new RenderProbe(GetViewport(), true);
            shimmer = field.GetNodeOrNull<ShimmerPass>(nameof(ShimmerPass));
            if (shimmer != null) RenderingServer.ViewportSetMeasureRenderTime(shimmer.GetViewportRid(), true);
            wall = start = System.Diagnostics.Stopwatch.GetTimestamp();
            t0 = ThreadTimes.Read();
            glue = new GlueProbe();
            chainRuns = Look.ChainSwing.Runs; chainTicks = Look.ChainSwing.Ticks; chainBytes = Look.ChainSwing.Bytes;
            // the bake's own frame time over the measured frames only (its swaps ran in the warm-up)
            RemoteBakes.ProcessMs = RemoteBakes.MaxProcessMs = 0; RemoteBakes.ProcessFrames = 0;
            RemoteBakes.ResetCheck();
            if (remotes != null)
            {
                remoteAnims = Under<AnimationPlayer>(remotes).ToArray();
                int skels = 0, bones = 0, skinned = 0;
                foreach (var sk in Under<Skeleton3D>(remotes)) { skels++; bones += sk.GetBoneCount(); }
                foreach (var mi in Under<MeshInstance3D>(remotes)) if (mi.Skin != null) skinned++;
                foreach (var a in remoteAnims)
                    if (animMode == "manual") a.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual;
                    else if (animMode == "off") a.Active = false;
                GD.Print($"census-rig {name} remotes {remotes.UserCount} players {remoteAnims.Length} skeletons {skels} bones {bones} skinned_meshes {skinned}");
            }
            gc0 = GC.CollectionCount(0); gc1 = GC.CollectionCount(1); gc2 = GC.CollectionCount(2); gcBytes = GC.GetTotalAllocatedBytes();
            GD.Print($"census-measure {name} start");
        }
        if (n <= 0) return;
        if (shots.Contains(n)) GetViewport().GetTexture().GetImage().SavePng(Env("MS2_CENSUS_SHOT").Replace(".png", $"-{n}.png"));
        if (animMode == "manual")
        {
            long a0 = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (var a in remoteAnims) if (IsInstanceValid(a)) a.Advance(delta);
            animList.Add(System.Diagnostics.Stopwatch.GetElapsedTime(a0).TotalMilliseconds);
        }
        frameList.Add(delta * 1000);
        long ts = System.Diagnostics.Stopwatch.GetTimestamp(); probe.Sample(); if (shimmer?.Active == true) { shimmerGpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(shimmer.GetViewportRid()); shimmerFrames++; } sampleUs += System.Diagnostics.Stopwatch.GetElapsedTime(ts).TotalMicroseconds; sampled++;
        // after the render probe's sample (it waits on the render thread): from here to the deferred stamp is the flush alone
        flushFrom = System.Diagnostics.Stopwatch.GetTimestamp();
        Callable.From(FlushEnd).CallDeferred();
        spanMs += span; ms += delta * 1000; maxMs = Math.Max(maxMs, delta * 1000);
        procMs += Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000; physMs += Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000;
        if (n % Win != 0) return;
        rows.Add(new[] { ms / Win, maxMs, probe.GpuAvg, probe.GpuMax, probe.CpuAvg, probe.DrawsAvg, probe.DrawsMax, probe.PrimsAvg, probe.PrimsMax, probe.ObjsMax, RenderProbe.VideoMem / 1048576.0, procMs / Win, physMs / Win, probe.ObjsAvg, spanMs / Win, pspanMs / Win });
        double wallMs = System.Diagnostics.Stopwatch.GetElapsedTime(wall).TotalMilliseconds / Win; wall = System.Diagnostics.Stopwatch.GetTimestamp();
        GD.Print($"census {name} w{n / Win} wall ms {wallMs:F2} frame ms {ms / Win:F2} max {maxMs:F1} process ms {procMs / Win:F2} physics ms {physMs / Win:F2} (per-second max) span ms {spanMs / Win:F2} physics span ms {pspanMs / Win:F2} ticks {pticks} | {probe.Line()}");
        GD.Print($"census-glue {name} w{n / Win} {glue.Line(Win)}");
        // the field's animation players: registered, stopped (unseen or far) and far (updated once per SkipInterval)
        anims ??= field.GetChildren().OfType<World.FieldContents>().FirstOrDefault()?.Animations;
        if (anims != null)
        {
            GD.Print($"census-far {name} w{n / Win} gate {(anims.SkipFar ? "on" : "off")} players {anims.Count} stopped {anims.PausedCount} far {anims.FarCount} span {spanMs / Win:F3} process {procMs / Win:F3} frame {ms / Win:F2}");
            if (farAb) anims.SkipFar = !anims.SkipFar;
        }
        if (chainAb && remotes != null)
        {
            // the remotes' chain swings (ShowPhysx on other PCs, EquipApplier.OtherPcPhysxShown): none when it is off
            int swings = Under<Look.ChainSwing>(remotes).Count();
            double cms = (Look.ChainSwing.Ticks - chainTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Win;
            GD.Print($"census-chain {name} w{n / Win} showphysx {EquipApplier.OtherPcPhysxShown()} swings {swings} runs/frame {(Look.ChainSwing.Runs - chainRuns) / (double)Win:F1} ms/frame {cms:F3} B/frame {(Look.ChainSwing.Bytes - chainBytes) / (double)Win:F1}");
        }
        chainRuns = Look.ChainSwing.Runs; chainTicks = Look.ChainSwing.Ticks; chainBytes = Look.ChainSwing.Bytes;
        if (glowAb)
        {
            // A/B under the same load: this window's glow lights shown or hidden (sampling runs in both), the next one the other
            GD.Print($"census-glow-ab {name} w{n / Win} lights {(EffectInstance.GlowLightsMax == 0 ? "hidden" : "shown")} gpu {probe.GpuAvg:F2} frame {ms / Win:F2}");
            EffectInstance.GlowLightsMax = EffectInstance.GlowLightsMax == 0 ? Ms2.Formats.World.EffectGlow.Cap : 0;
        }
        ms = 0; maxMs = 0; procMs = 0; physMs = 0; spanMs = 0; pspanMs = 0; pticks = 0;
        if (n < frames) return;
        var t1 = ThreadTimes.Read();
        double wallS = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalSeconds;
        var skip = rows.Skip(1).ToList();   // the first window still holds the probe's first frames
        string Avg(int i, string f = "F2") => skip.Average(r => r[i]).ToString(f, System.Globalization.CultureInfo.InvariantCulture);
        string Max(int i, string f = "F2") => skip.Max(r => r[i]).ToString(f, System.Globalization.CultureInfo.InvariantCulture);
        string PerFrame(double v) => (v / n).ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
        string sched = t0 == null || t1 == null ? "main_oncpu - main_runq_wait - main_user - main_kernel - all_user - all_kernel - main_vcsw -"
            : $"main_oncpu {PerFrame(t1.OnCpuMs - t0.OnCpuMs)} main_runq_wait {PerFrame(t1.WaitMs - t0.WaitMs)} main_user {PerFrame(t1.UserMs - t0.UserMs)} main_kernel {PerFrame(t1.KernelMs - t0.KernelMs)} " +
              $"all_user {PerFrame(t1.AllUserMs - t0.AllUserMs)} all_kernel {PerFrame(t1.AllKernelMs - t0.AllKernelMs)} main_vcsw {PerFrame(t1.Vcsw - t0.Vcsw)}";
        GD.Print($"census-summary {name} frames {n} wall_s {wallS:F1} fps {(n / wallS):F1} frame_ms {Avg(0)} frame_max {Max(1, "F1")} gpu_avg {Avg(2)} gpu_worst_window {Max(2)} gpu_max {Max(3)} rcpu {Avg(4)} " +
                 $"proc_span {Avg(14)} phys_span_per_frame {Avg(15)} process_maxps {Avg(11)} physics_maxps {Avg(12)} {sched} " +
                 $"drawn {Avg(13, "F0")} draws {Avg(5, "F0")} draws_max {Max(6, "F0")} prims {Avg(7, "F0")} prims_max {Max(8, "F0")} drawn_max {Max(9, "F0")} vmem {Max(10, "F1")} shimmer_gpu {shimmerGpu / Math.Max(1, n):F2} shimmer_frames {shimmerFrames} sample_us {sampleUs / Math.Max(1, sampled):F1}" +
                 (hits > 0 ? $" hits {hitCount} hit_us {hitTicks * 1e6 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, hitCount):F2} hit_bytes {(double)hitBytes / Math.Max(1, hitCount):F1} damage_numbers {damage?.Count ?? -1}" : ""));
        var glow = EffectInstance.Glowing;
        double stepMs = glow.Frames > 0 ? EffectInstance.GlowTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / glow.Frames : 0;
        GD.Print($"census-glow {name} on {glow.On} effects {glow.Count} shown {glow.Shown} made {glow.Made} others {EffectInstance.GlowOthers} frames {glow.Frames} samples {glow.Samples} step_ms {stepMs:F4}");
        GD.Print($"census-glue-calls {name} {GlueProbe.Hist(n, 60)}");
        static string Pct(List<double> l, double q) { if (l.Count == 0) return "-"; var c = l.OrderBy(x => x).ToList(); return c[Math.Min(c.Count - 1, (int)(q * c.Count))].ToString("F2", System.Globalization.CultureInfo.InvariantCulture); }
        static string Mean(List<double> l) => l.Count == 0 ? "-" : l.Average().ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
        GD.Print($"census-anim {name} mode {animMode} players {remoteAnims.Length} frame_p50 {Pct(frameList, 0.5)} frame_p99 {Pct(frameList, 0.99)} frame_worst {Pct(frameList, 1)} " +
                 $"anim_ms {Mean(animList)} anim_p99 {Pct(animList, 0.99)} anim_worst {Pct(animList, 1)} flush_ms {Mean(flushList)} flush_p99 {Pct(flushList, 0.99)} flush_worst {Pct(flushList, 1)} " +
                 $"gc0 {GC.CollectionCount(0) - gc0} gc1 {GC.CollectionCount(1) - gc1} gc2 {GC.CollectionCount(2) - gc2} alloc_kb_per_frame {(GC.GetTotalAllocatedBytes() - gcBytes) / 1024.0 / Math.Max(1, n):F1}");
        if (remotes?.Bakes is { } bakes) GD.Print($"census-bake {name} {bakes.Line()}");
        string bakeFail = RemoteBakes.Check ? RemoteBakes.CheckFailure() : null;
        if (RemoteBakes.Check) GD.Print($"census-bake-check {name} {RemoteBakes.CheckLine()} {(bakeFail == null ? "ok" : "FAIL " + bakeFail)}");
        if (System.Environment.GetEnvironmentVariable("MS2_CENSUS_SITES") == "1") GD.Print($"census-glue-sites {name} {GlueProbe.Sites(n, 40)}");
        var size = DisplayServer.WindowGetSize();
        GD.Print($"census-device {name} display {DisplayServer.GetName()} window {size.X}x{size.Y} vsync {DisplayServer.WindowGetVsyncMode()} | {RenderProbe.Device()}");
        GD.Print($"census-audio {name} {StreamFeeder.Line(wallS)}");
        VisCensus();
        if (Env("MS2_CENSUS_SHOT").Length > 0) GetViewport().GetTexture().GetImage().SavePng(Env("MS2_CENSUS_SHOT"));
        GetTree().Quit(bakeFail == null ? 0 : 1);
    }

    /// <summary>The main thread's and the whole process's CPU time (Linux /proc; null elsewhere). On-CPU and run-queue wait
    /// are the scheduler's ns counters; user and kernel are clock ticks (USER_HZ 100), so 10 ms steps.</summary>
    sealed class ThreadTimes
    {
        public double OnCpuMs, WaitMs, UserMs, KernelMs, AllUserMs, AllKernelMs, Vcsw;

        static string[] StatFields(string file)
        {
            var s = System.IO.File.ReadAllText(file);
            return s[(s.LastIndexOf(')') + 2)..].Split(' ');   // after "pid (comm) ": field 3 (state) is index 0
        }

        public static ThreadTimes Read()
        {
            try
            {
                if (!System.IO.File.Exists("/proc/thread-self/schedstat")) return null;
                var ss = System.IO.File.ReadAllText("/proc/thread-self/schedstat").Split(' ');
                var st = StatFields("/proc/thread-self/stat");
                var all = StatFields("/proc/self/stat");
                double vcsw = 0;
                foreach (var line in System.IO.File.ReadLines("/proc/thread-self/status"))
                    if (line.StartsWith("voluntary_ctxt_switches:", StringComparison.Ordinal)) vcsw = double.Parse(line[24..].Trim());
                // stat fields 14/15 (utime/stime) are indexes 11/12 here
                return new ThreadTimes
                {
                    OnCpuMs = long.Parse(ss[0]) / 1e6, WaitMs = long.Parse(ss[1]) / 1e6,
                    UserMs = long.Parse(st[11]) * 10.0, KernelMs = long.Parse(st[12]) * 10.0,
                    AllUserMs = long.Parse(all[11]) * 10.0, AllKernelMs = long.Parse(all[12]) * 10.0, Vcsw = vcsw,
                };
            }
            catch (Exception e) when (e is System.IO.IOException or FormatException or IndexOutOfRangeException or UnauthorizedAccessException)
            {
                GD.PushWarning("census: no thread times: " + e.Message);
                return null;
            }
        }
    }

    /// <summary>Visible geometry instances in the camera frustum by distance, and how many of them have their center, top and
    /// side ray-blocked by field collision from the camera (an occlusion estimate: collision is not the drawn mesh).</summary>
    void VisCensus()
    {
        var cam = GetViewport().GetCamera3D(); if (cam == null) return;
        var planes = cam.GetFrustum();
        var space = cam.GetWorld3D().DirectSpaceState;
        var exclude = new Godot.Collections.Array<Rid>(); if (player != null) exclude.Add(player.GetRid());
        float[] edges = { 1500, 3000, 6000, 12000, float.MaxValue };
        var n = new int[5]; var surf = new int[5]; var hidden = new int[5]; var hiddenSurf = new int[5];
        int total = 0, multiInst = 0, shadowOnly = 0, mmIn = 0, inF = 0;
        Vector3 eye = cam.GlobalPosition;
        foreach (var gi in Under<GeometryInstance3D>(GetTree().Root))
        {
            if (!gi.IsVisibleInTree()) continue;
            total++;
            if (gi.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly) { shadowOnly++; continue; }
            var box = gi.GlobalTransform * gi.GetAabb();
            if (!InFrustum(planes, box)) continue;
            inF++;
            int sc = gi is MeshInstance3D mi && mi.Mesh != null ? mi.Mesh.GetSurfaceCount() : 1;
            if (gi is MultiMeshInstance3D mm && mm.Multimesh != null) { mmIn++; multiInst += mm.Multimesh.VisibleInstanceCount < 0 ? mm.Multimesh.InstanceCount : mm.Multimesh.VisibleInstanceCount; }
            var c = box.GetCenter();
            float d = eye.DistanceTo(c);
            int b = 0; while (d >= edges[b]) b++;
            n[b]++; surf[b] += sc;
            bool Blocked(Vector3 to)
            {
                var q = PhysicsRayQueryParameters3D.Create(eye, to); q.Exclude = exclude;
                var hit = space.IntersectRay(q);
                // hidden only when the first hit is outside the instance's own (grown) box: its own collision does not hide it
                return hit.Count > 0 && !box.Grow(30).HasPoint((Vector3)hit["position"]) && eye.DistanceTo((Vector3)hit["position"]) < eye.DistanceTo(to);
            }
            var e = box.Size * 0.5f;
            if (Blocked(c) && Blocked(c + new Vector3(0, e.Y, 0)) && Blocked(c + cam.GlobalBasis.X * Math.Max(e.X, e.Z))) { hidden[b]++; hiddenSurf[b] += sc; }
        }
        string[] lab = { "<1500u", "1500-3000u", "3000-6000u", "6000-12000u", ">12000u" };
        GD.Print($"census-vis {name} geometry visible {total} shadow-only {shadowOnly} in-frustum {inF} (multimesh {mmIn}, {multiInst} instances) in-frustum by camera distance (instances/surfaces, ray-hidden instances/surfaces): " +
                 string.Join(", ", Enumerable.Range(0, 5).Select(i => $"{lab[i]} {n[i]}/{surf[i]} hidden {hidden[i]}/{hiddenSurf[i]}")));
    }

    static bool InFrustum(Godot.Collections.Array<Plane> planes, Aabb b)
    {
        var c = b.GetCenter(); var e = b.Size * 0.5f;
        foreach (var p in planes)
        {
            float r = Math.Abs(p.Normal.X) * e.X + Math.Abs(p.Normal.Y) * e.Y + Math.Abs(p.Normal.Z) * e.Z;
            if (p.DistanceTo(c) > r) return false;
        }
        return true;
    }
}
