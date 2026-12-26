using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Skills;
using Ms2Godot.Movement;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless measurement (res://tests/remote_motion.tscn): how well another player's screen follows a player, per kind of
/// movement and per connection. A real <see cref="Player"/> is driven through each kind, the records it sends go through a
/// simulated ordered connection (delay, jitter, a lost segment holds everything behind it) and a real
/// <see cref="RemotePc"/> plays them. Per kind the error is taken at the delay that fits best (so the connection's own
/// delay does not count as an error), with the fit's delay less the connection's: what the display adds. A key pressed for
/// one frame and a key let go just past an edge must not draw the other player back by more than 10 units with the playout.
/// MS2_MOTION_ONLY=&lt;kind,kind&gt; and MS2_MOTION_NET=&lt;name,name&gt; pick a part;
/// MS2_MOTION_SEED=&lt;n&gt; picks another draw of the jitter and the lost segments.
/// </summary>
public partial class RemoteMotionCheck : Node3D
{
    const float Dt = 1f / 60f;
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    sealed record Net(string Name, double Rtt, double Jitter, double Loss);
    static readonly Net[] Nets =
    [
        new("0", 0, 0, 0), new("0+2%", 0, 0, 0.02),
        new("80", 0.08, 0.015, 0), new("80+2%", 0.08, 0.015, 0.02),
        new("200", 0.2, 0.04, 0), new("200+2%", 0.2, 0.04, 0.02),
    ];

    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    PackSet packs;
    ModelBuilder builder;
    Player pc;
    RemotePc remote;
    MethodInfo step;
    readonly object[] stepArgs = { (double)Dt };
    int frames;

    static readonly Vector3 Land = Vector3.Zero, Ledge = new(0, 0, 9000), Water = new(9000, 0, 0), LadderAt = new(-9000, 0, 0), Lift = new(0, 0, -12000);

    // the platform kinds
    Ms2.Ui.BreakableObjects markers;
    Ms2.Ui.BreakableObjects.Marker marker;
    StaticBody3D platformBox;
    long platformMs;
    readonly Climbables climbs = new();
    readonly Climbables noClimbs = new();

    double now;                                  // the simulated clock
    readonly List<(double At, bool Ride, bool Early, List<StateSync> Records)> wire = new();
    int wireNext;
    int copies;                                    // early copies sent
    bool early;                                    // the connection takes early copies (extension RemoteMotion)
    double lastSent = -1, lastArrival, records;
    Random rng;
    Net net;
    readonly List<Vector3> own = new(), seen = new();
    readonly List<(int Own, int Seen, float Buffer)> states = new();
    readonly List<string> got = new();
    bool deliver, dashHeld, riding;
    RemotePc ridee;
    Mount ownMount;
    GlideData glideRow;
    Ms2.Formats.World.RegionSkillObjects zone;

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        MoveConfig.LoadConstants(packs);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        Box(Land + new Vector3(0, -50, 0), new Vector3(8000, 100, 8000), 0, "stone");
        Box(Ledge + new Vector3(0, -50, 0), new Vector3(8000, 100, 8000), 0, "stone");
        Box(Ledge + new Vector3(0, 225, 0), new Vector3(900, 450, 900), 0, "stone");
        Box(Water + new Vector3(0, -75, 0), new Vector3(8000, 150, 8000), MoveConfig.WaterGroup, "water");
        Box(LadderAt + new Vector3(0, -50, 0), new Vector3(4000, 100, 4000), 0, "stone");
        for (int i = 0; i < 3; i++)
            climbs.All.Add(new Climbables.Climb { Name = "ladder", Position = LadderAt + new Vector3(0, i * MoveConfig.LadderSpan, 0), YawDeg = 0, Extrude = 0, Usable = true });

        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Gender = bodyDir == "male" ? 0 : 1;
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.Live = true;
        pc.BoundsMin = new Vector3(-30000, -30000, -3000);
        pc.BoundsMax = new Vector3(30000, 30000, 6000);
        pc.ServerTick = () => (int)Math.Round(now * 1000);
        pc.StateSyncOut += list => Send(list.ConvertAll(r => r.Record), false);
        pc.RideSyncOut += list => Send(list.ConvertAll(r => r.Record), true);
        pc.EarlySync = () => early;
        pc.EarlySyncOut += (r, _, ride) => Send(new List<StateSync> { r }, ride, true);
        pc.CameraYaw = 0;                              // camera forward godot -z: right is +x, and the record's field for it
        var (ex, ey, ez) = Ms2.Net.CameraMath.Euler(0, -600, 400, 0, 0, 0);
        pc.CameraEuler = new Vector3(ex, ey, ez);
        pc.AttackKeyDown = () => dashHeld;
        pc.SkillKeyHeld = _ => dashHeld;
        pc.CurrentEp = () => 100;
        pc.OwnSkillUse = _ => true;
        step = typeof(Player).GetMethod("Step", Private);

        var rmd = builder.LoadModel("female/f_body.nif");
        var rv = builder.Build(rmd, "Female");
        var ra = rv.GetNode<AnimationPlayer>("Model/AnimationPlayer");
        remote = RemotePc.Create("Remote", rv, ra, ActionAnims.Load(packs, builder, rmd, ra, "female"), MoveConfig.SceneGravity, Land, 0, faceGrids);
        for (int kind = 0; kind < 3; kind += 2) { remote.SetStat(kind, MoveSpeedRate.MovementSpeedStat, 100); remote.SetStat(kind, MoveSpeedRate.MountSpeedStat, 100); }
        remote.States.Climbs = new RemoteClimbs(() => climbs);
        AddChild(remote.Body);
        MakePlatform();
        glideRow = Ms2.Ui.Skills.GlideDataTable.Shared(packs).Rows.First(r => r.HorizontalVelocity > 0 && r.HeightLimit > 0);
        remote.States.Glide = new Ms2.Ui.Skills.RemoteGlide((_, _, _) => glideRow, (_, _) => true, () => pc.BoundsMax.Y, () => 0f);
        remote.States.GroundDistance = remote.GroundDistanceWithin;
        remote.States.HasSkillLevel = (_, _) => true;
        zone = new Ms2.Formats.World.RegionSkillObjects();
        zone.Add(new Ms2.Formats.World.RegionSkillObject
        {
            Id = 1, Points = new[] { new Ms2.Formats.Model.Vec3(Land.X - 200, -Land.Z, Land.Y) },
            Attr = new Ms2.Formats.World.SkillMotion { PushCylinder = new Ms2.Formats.World.PushCylinder(300, 0, 3000, 100, 350) },
        });
        int id = FirstMountId();
        ownMount = Mount.Load(packs, builder, id);
        ridee = RemotePc.CreateRidee("Ridee", Mount.Load(packs, builder, id), MoveConfig.SceneGravity, Land + Vector3.Up * 25f, 0, faceGrids);
        for (int kind = 0; kind < 3; kind += 2) { ridee.SetStat(kind, MoveSpeedRate.MovementSpeedStat, 100); ridee.SetStat(kind, MoveSpeedRate.MountSpeedStat, 100); }
        AddChild(ridee.Body);
    }

    int FirstMountId()
    {
        foreach (var e in packs.List("Xml").Where(e => e.StartsWith("riding/", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(e), out int id)) continue;
            try
            {
                var m = Mount.Load(packs, builder, id);
                bool ok = m.Data.RunSpeed > 0 && m.SeatBone >= 0 && m.Data.AniPCRun != m.Data.AniPCIdle;
                m.Visual.Free();
                if (ok) return id;
            }
            catch (Exception) { }
        }
        throw new InvalidOperationException("no mount with a model and a run speed");
    }

    void Box(Vector3 at, Vector3 size, int group, string material)
    {
        var sb = new StaticBody3D { Position = at, CollisionLayer = 1u << group };
        sb.SetMeta(FieldBuilder.GroupMeta, group);
        var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = size } };
        FieldBuilder.TagGround(cs, material);
        if (group == MoveConfig.WaterGroup) cs.SetMeta(FieldBuilder.KindMeta, MoveConfig.WaterGroup);
        sb.AddChild(cs);
        AddChild(sb);
    }

    static Vector3 FieldToGodot(Ms2.Formats.Model.Vec3 v) => new((float)v.X, (float)v.Z, (float)-v.Y);

    // a moving breakable that goes 600 up and 600 sideways and back, for ever
    void MakePlatform()
    {
        const string Id = "motion_platform";
        var raw = new Ms2.Formats.World.XEntity { Id = Id, ModelName = "MS2BreakableNIF", Name = Id };
        raw.Props["Position"] = $"{Lift.X}, {-Lift.Z}, 300";
        raw.Props["Rotation"] = "0, 0, 0";
        raw.Props["moveDirection"] = "1, 0, 1";
        raw.Props["moveDistance"] = "600";
        raw.Props["moveDuration"] = "2";
        raw.Props["moveStopDurationS"] = "1";
        raw.Props["moveStopDurationE"] = "1";
        raw.Props["moveRoundType"] = "2";
        var flat = new Ms2.Formats.World.FlatModel { Name = "MS2BreakableNIF" };
        flat.Mixins.Add("MS2Breakable");
        markers = new Ms2.Ui.BreakableObjects();
        markers.AttachField(new[] { new Ms2.Formats.World.FieldEntity { Raw = raw, Flat = flat } });
        marker = markers.Find(Id);
        platformBox = new StaticBody3D { Name = "Platform", CollisionLayer = 1, CollisionMask = 0 };
        var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(1200, 20, 1200) } };
        shape.SetMeta(FieldBuilder.BreakableMeta, Id);
        platformBox.AddChild(shape);
        AddChild(platformBox);
        markers.Update(0, 0);
        PlacePlatform();
    }

    void PlacePlatform()
    {
        platformBox.GlobalPosition = FieldToGodot(marker.Position) + new Vector3(0, -10, 0);
        platformBox.ForceUpdateTransform();
    }

    // ---- the connection ------------------------------------------------------------------------------------------------

    // One packet over the two hops (sender to server, server to receiver): half the round trip each with its own jitter; a
    // lost segment comes again after a fast retransmit when others follow it closely, else after the retransmit timer; the
    // stream is ordered, so everything behind it waits.
    void Send(List<StateSync> list, bool ride, bool copy = false)
    {
        records += list.Count;
        if (copy) copies++;
        if (!deliver) return;
        double at = now;
        for (int hop = 0; hop < 2; hop++)
        {
            at += net.Rtt / 2 + rng.NextDouble() * net.Jitter;
            if (rng.NextDouble() < net.Loss) at += (now - lastSent < 0.05 ? 0.05 : 0.2) + net.Rtt;
        }
        lastSent = now;
        lastArrival = Math.Max(lastArrival, at);
        wire.Add((lastArrival, ride, copy, list));
    }

    void Frame(Action<double> input, double t)
    {
        platformMs += 1000 / 60;
        markers.Update(platformMs, (int)platformMs);
        PlacePlatform();
        input?.Invoke(t);
        step.Invoke(pc, stepArgs);
        pc.Anim?.Advance(Dt);
        string arrived = "";
        while (wireNext < wire.Count && wire[wireNext].At <= now)
        {
            var to = wire[wireNext].Ride ? ridee : remote;
            foreach (var r in wire[wireNext].Records) arrived += $" {r.State:x}:{r.Unknown3}@{r.Position.X},{r.Position.Y},{r.Position.Z}";
            bool copy = wire[wireNext].Early;
            foreach (var r in wire[wireNext++].Records)
                if (copy) to.States.ReceiveEarly(SyncRecord.From(r));
                else to.States.Receive(SyncRecord.From(r));
        }
        remote.Tick(Dt);
        remote.Anim?.Advance(Dt);
        if (riding) RemoteLayer.TickRide(remote, remote.Visual, ridee, Dt);
        got.Add(arrived);
        states.Add((pc.ClientStateId, riding ? ridee.States.Cur : remote.States.Cur, (float)(remote.States.Playout?.Delay ?? 0)));
        own.Add(pc.GlobalPosition);
        seen.Add(riding ? ridee.Body.Position + ridee.Visual.Position : remote.Body.Position + remote.Visual.Position);
        now += Dt;
    }

    // ---- the kinds -----------------------------------------------------------------------------------------------------

    sealed record Kind(string Name, Vector3 Start, double Seconds, Action<RemoteMotionCheck, double> Input, Action<RemoteMotionCheck> Begin = null, Action<RemoteMotionCheck> End = null);

    static readonly Vector2[] Dirs = [new(1, 0), new(0, 1), new(-1, 0), new(0, -1), new(0.7f, 0.7f), new(-0.7f, -0.7f)];

    bool Every(double t, double period, double hold, double from = 0) => t >= from && (t - from) % period < hold;

    static readonly Kind[] Kinds =
    [
        new("walk", Land, 6, (c, t) => c.pc.Input2 = Dirs[(int)(t / 0.8) % 4]),
        new("taps", Land, 6, (c, t) => c.pc.Input2 = c.Every(t, 0.45, 0.2) ? Dirs[(int)(t / 0.45) % 4] : Vector2.Zero),
        new("tap-frame", Land, 6, (c, t) => c.pc.Input2 = c.Every(t, 0.45, Dt * 0.9) ? Dirs[(int)(t / 0.45) % 4] : Vector2.Zero),
        new("jump-stand", Land, 6, (c, t) => { c.pc.Input2 = Vector2.Zero; c.pc.JumpHeld = c.Every(t, 1.3, 0.1); }),
        new("jump-walk", Land, 6, (c, t) => { c.pc.Input2 = Dirs[(int)(t / 1.7) % 4]; c.pc.JumpHeld = c.Every(t, 1.0, 0.1); }),
        new("jump-turn", Land, 6, (c, t) => { c.pc.JumpHeld = c.Every(t, 1.2, 0.1); c.pc.Input2 = Dirs[(int)((t + 0.9) / 0.6) % 4]; }),
        new("fall", Ledge + new Vector3(300, 455, 0), 3, (c, t) => c.pc.Input2 = new Vector2(1, 0)),
        // the keys let go in the first frame off the edge: the body drifts on while it falls
        new("edge", Ledge + new Vector3(150, 455, 0), 3, (c, t) => c.pc.Input2 = c.pc.Grounded && c.pc.GlobalPosition.Y > 300 ? new Vector2(1, 0) : Vector2.Zero),
        new("swim", Water + new Vector3(0, 60, 0), 6, (c, t) => c.pc.Input2 = t % 1.6 < 1.3 ? Dirs[(int)(t / 0.8) % 4] : Vector2.Zero),
        new("ladder", LadderAt + new Vector3(10, 0, 10), 6, (c, t) => c.pc.Input2 = t < 0.1 ? new Vector2(0, 1) : t < 1 ? Vector2.Zero : t < 2.2 ? new Vector2(0, 1) : t < 2.6 ? Vector2.Zero : t < 3.4 ? new Vector2(0, -1) : t < 4 ? Vector2.Zero : new Vector2(0, 1),
            c => c.pc.Climbs = c.climbs, c => c.pc.Climbs = c.noClimbs),
        new("push", Land, 4, (c, t) =>
        {
            c.pc.Input2 = Vector2.Zero;
            if (!c.Every(t, 1.2, Dt * 0.9)) return;
            foreach (var p in new[] { c.pc.Push }) { p.Dir = new System.Numerics.Vector3((int)(t / 1.2) % 2 == 0 ? 1 : -1, 0, 0); p.Speed = 2f; p.Duration = 0.3f; p.Time = 0; p.SetCurve(0); }
        }),
        new("platform", default, 8, (c, t) => c.pc.Input2 = t is > 3 and < 3.4 ? new Vector2(1, 0) : t is > 6 and < 6.4 ? new Vector2(-1, 0) : Vector2.Zero,
            c => { c.pc.Platforms = c.remote.Platforms = c.markers; }, c => { c.pc.Platforms = c.remote.Platforms = null; }),
        new("dash", Water + new Vector3(0, 60, 0), 6, (c, t) =>
        {
            c.pc.Input2 = Dirs[(int)(t / 1.5) % 4];
            c.dashHeld = c.Every(t, 1.5, 0.6, 0.4);
            if (c.Every(t, 1.5, Dt * 0.9, 0.4)) c.pc.StartSwimDash(20000001, 20);
        }, null, c => c.dashHeld = false),
        new("zone", Land, 4, (c, t) => c.pc.Input2 = t % 1.5 < 0.9 ? new Vector2(-1, 0) : Vector2.Zero,
            c => c.pc.ForceRegions = c.remote.ForceRegions = c.zone, c => c.pc.ForceRegions = c.remote.ForceRegions = null),
        new("glide", Land, 6, (c, t) =>
        {
            if (c.pc.ClientStateId != 0x46 && t < 0.1) c.pc.StartGlide(1, 1, c.glideRow);
            c.pc.Input2 = t % 2 < 1.4 ? Dirs[(int)(t / 1.0) % 4] : Vector2.Zero;
            c.pc.JumpHeld = t % 3 < 1;
        }, null, c => c.pc.GlideFallback()),
        new("glide-stand", Land, 6, (c, t) =>
        {
            c.pc.Input2 = Vector2.Zero;
            c.pc.JumpHeld = t < 0.1;
            if (t is > 0.3 and < 0.4 && !c.pc.IsGliding) c.pc.StartGlide(1, 1, c.glideRow);
        }, null, c => c.pc.GlideFallback()),
        new("ride-walk", Land, 6, (c, t) => c.pc.Input2 = Dirs[(int)(t / 0.8) % 4], c => c.Ride(true), c => c.Ride(false)),
        new("ride-jump", Land, 6, (c, t) => { c.pc.Input2 = Dirs[(int)(t / 1.7) % 4]; c.pc.JumpHeld = c.Every(t, 1.0, 0.1); }, c => c.Ride(true), c => c.Ride(false)),
        new("death", Land, 3, (c, t) =>
        {
            c.pc.Input2 = t < 0.8 || t > 2.2 ? new Vector2(1, 0) : Vector2.Zero;
            if (c.Every(t, 100, Dt * 0.9, 0.8)) c.pc.EnterDead(true, 0);
            if (c.Every(t, 100, Dt * 0.9, 1.8)) c.pc.EnterRevival();
        }),
        new("warp", Land, 4, (c, t) =>
        {
            c.pc.Input2 = new Vector2(1, 0);
            if (c.Every(t, 1.3, Dt * 0.9, 1)) c.pc.ServerMoveByPortal(c.pc.GlobalPosition + new Vector3(-900, 0, 0), 0);
        }),
    ];

    void Ride(bool on)
    {
        if (on) { pc.RideOn(ownMount); remote.States.RideOn(ridee.States, 1, 1); }
        else { pc.RideOff(); remote.States.RideOff(true, 100, 100); }
        riding = on;
    }

    void Place(Kind k)
    {
        k.Begin?.Invoke(this);
        platformMs = 0;                                // the platform waits at its start for a second
        markers.Update(0, 0);
        PlacePlatform();
        var at = k.Name == "platform" ? FieldToGodot(marker.Position) + new Vector3(0, 0.5f, 0) : k.Start;
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        pc.Push.Reset();
        pc.GlobalPosition = at;
        pc.ResetMotion();
        remote.States.FlushHeld();
        remote.Body.Position = at;
        remote.ClearHits();
        ridee.ClearHits();
        remote.Visual.Position = Vector3.Zero;
        ridee.States.FlushHeld();
        ridee.Body.Position = at;
        ridee.Visual.Position = Vector3.Zero;
    }

    void Line(Net n, Kind k, int from)
    {
        int count = own.Count - from;
        // the best fitting whole-frame delay, by the mean flat + height distance
        int best = 0; double bestMean = double.MaxValue;
        for (int lag = 0; lag <= 60; lag++)
        {
            double sum = 0;
            for (int i = 0; i < count; i++) sum += seen[from + i].DistanceTo(own[from + i - lag]);
            if (sum / count < bestMean - 1e-6) { bestMean = sum / count; best = lag; }
        }
        var errs = new List<float>(count);
        float high = 0; int snaps = 0; float worstStep = 0; double jerk = 0;
        Vector3 way = Vector3.Zero; float back = 0, worstBack = 0;   // the longest way drawn against the one the player goes
        for (int i = 0; i < count; i++)
        {
            var a = seen[from + i]; var b = own[from + i - best];
            errs.Add(a.DistanceTo(b));
            high = Math.Max(high, Math.Abs(a.Y - b.Y));
            float extra = ((a - seen[from + i - 1]) - (b - own[from + i - best - 1])).Length();
            jerk += extra;
            worstStep = Math.Max(worstStep, extra);
            if (extra > 20f) snaps++;
            var went = (b - own[from + i - best - 1]) with { Y = 0 };
            if (went.LengthSquared() > 0.01f) way = went.Normalized();
            float along = (a - seen[from + i - 1]).Dot(way);
            back = along < 0 ? back - along : 0;
            worstBack = Math.Max(worstBack, back);
        }
        if (remote.States.Playout != null && k.Name is ("edge" or "tap-frame") && worstBack > 10f)
            fails.Add($"{n.Name} {k.Name}: the other player is drawn {worstBack:0.0} units back");
        errs.Sort();
        if (System.Environment.GetEnvironmentVariable("MS2_MOTION_TRACE") == k.Name)
            for (int i = 1; i < count; i++)
                GD.Print($"trace\t{i}\t{own[from + i].X:0.0}\t{own[from + i].Y:0.0}\t{own[from + i].Z:0.0}\t{seen[from + i].X:0.0}\t{seen[from + i].Y:0.0}\t{seen[from + i].Z:0.0}\t{(own[from + i] - own[from + i - 1]).Length() / Dt:0}\t{states[from + i].Own:x}/{states[from + i].Seen:x}\t{states[from + i].Buffer * 1000:0}\t{got[from + i]}");
        GD.Print($"motion\t{n.Name}\t{k.Name}\tlag {best * Dt * 1000:0} ms (net {n.Rtt * 1000 + n.Jitter * 1000:0}, buffer {(remote.States.Playout?.Delay ?? 0) * 1000:0})\tmean {errs.Average():0.0}\tp95 {errs[(int)(count * 0.95)]:0.0}\tmax {errs[^1]:0.0}\theight {high:0.0}\tsnaps {snaps} worst {worstStep:0}\tback {worstBack:0.0}\trec/s {records / k.Seconds:0.0} (early {copies / k.Seconds:0.0})\tstate {pc.ClientStateId:x}/{remote.States.Cur:x}");
    }

    void Run(Net n, bool playout)
    {
        net = n;
        rng = new Random(int.TryParse(System.Environment.GetEnvironmentVariable("MS2_MOTION_SEED"), out int seed) ? seed : 7);
        wire.Clear(); wireNext = 0; lastArrival = 0; lastSent = -1;
        own.Clear(); seen.Clear(); states.Clear(); got.Clear();
        now = lastArrival = Math.Ceiling(now) + 1;
        remote.States.Playout = ridee.States.Playout = playout ? new PlayoutClock() : null;
        deliver = true;
        var only = System.Environment.GetEnvironmentVariable("MS2_MOTION_ONLY")?.Split(',');
        // the connection's clock needs its samples first, as a field with people walking gives it
        Place(Kinds[0]);
        for (int i = 0; i < 6 * 60; i++) { remote.States.Playout?.Tick(Dt); Frame(t => pc.Input2 = Dirs[(int)(t / 0.8) % 4], i * (double)Dt); }
        foreach (var k in Kinds)
        {
            if (only != null && !only.Contains(k.Name)) continue;
            Place(k);
            for (int i = 0; i < 90; i++)
            {
                remote.States.Playout?.Tick(Dt);
                if (i == 5) pc.ForceSyncStep();
                Frame(null, 0);
            }
            int from = own.Count;
            records = copies = 0;
            for (int i = 0; i < k.Seconds * 60; i++) { remote.States.Playout?.Tick(Dt); Frame(t => k.Input(this, t), i * (double)Dt); }
            Line(n, k, from);
            pc.Input2 = Vector2.Zero;
            pc.JumpHeld = false;
            k.End?.Invoke(this);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (++frames == 3) { remote.Spawn(); ridee.Spawn(); }
        if (frames != 6) return;
        SetPhysicsProcess(false);
        try
        {
            var nets = System.Environment.GetEnvironmentVariable("MS2_MOTION_NET")?.Split(',');
            var modes = System.Environment.GetEnvironmentVariable("MS2_MOTION_MODE")?.Split(',');
            foreach (var (mode, title) in new[] { ("queue", "the original client's queue alone"), ("playout", "with the playout"), ("early", "with the playout and early copies") })
            {
                if (modes != null && !modes.Contains(mode)) continue;
                GD.Print($"motion: {title}");
                early = mode == "early";
                foreach (var n in Nets) if (nets == null || nets.Contains(n.Name)) Run(n, mode != "queue");
            }
        }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        GD.Print($"remote motion: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
