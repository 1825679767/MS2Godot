using System.Runtime.CompilerServices;
using Godot;
using Ms2.Formats.Model;

namespace Ms2Godot.World;

/// <summary>
/// Stops the field's own animation players while nothing they move can be seen, and advances each by the time it missed when
/// it can be seen again, so every drawn frame shows the pose continuous playback gives. Covers the bodies FieldNpcs places
/// (stand-in npcs, mobs, actors, trigger/interact/breakable actors) and FieldProps' animated props. Their sequences have only
/// transform tracks: no text keys, method tracks or finished signals are read from them, so nothing but the pose depends on
/// their playback. Live npcs (NpcLayer) are registered with a test of their own (<see cref="AddLive"/>): their text keys and
/// finished signals drive sound and gameplay, so they stop only while that test holds (a looping sequence with nothing queued,
/// past its cross-fade, alive, nothing hung on a bone) and NpcLayer settles them before it plays, seeks or reads them.
/// Reactors and remote players are not registered.
///
/// A seen player far from the focus also updates less often, as the client's CMeshUpdateGate does (GameObject's ctor,
/// gameobject.cpp:201-206: one per GameObject but the own pc, whose vfunc_47 holds it off, mypc.cpp:4847): from
/// <see cref="SkipDistance"/> on (SkipFrameDistanceGameObject, 2000) its pose is updated once per <see cref="SkipInterval"/>
/// (1 / SkipFrameGameObject, 5 per second), the time since its last update paid in one Advance; nearer it runs every frame.
/// The distance is GameObject::FUN_14123daa0's, to the focus WorldService::Update measures from (worldservice_1.cpp:9671-9698):
/// the camera's target (<see cref="Focus"/>): the own pc, or its mount while it rides (the body's position), as the default mode
/// (GameObject vfunc_54 mode 0, gameobject.cpp:1111-1135), or the pc or npc the camera follows while observing, on a trigger
/// camera or a construction guide (mode 1). STILL-OPEN: mode 2 (MyPC::FUN_14152a640, team observe: far from 4000 off the
/// camera's target) is not ported. CMeshUpdateGate::FUN_14176f500 (unit_14176f2a0_meshupdategate.cpp:71-103) is
/// the test (far at distance &gt;= the line) and IsUpdateDue (:122-145) the interval (due once the time since the last update
/// is at least the interval; the update restarts it). Only the drawn pose is spaced out, as only the client's scene graph
/// update is: a live npc's test (MayStop) still holds it running every frame, so its keys and ends come on time.
/// Unlike the client, the players' updates are spread over the interval (<see cref="Entry.Phase"/>): the client updates every
/// far object that turned far on the same frame on one frame together, every 0.2 s, and that frame carries the whole cost.
///
/// "Can be seen" is conservative:
/// - a sphere around the model that holds every vertex at every pose of its sequence (<see cref="Reach"/>), not the rest pose;
/// - against the field camera's frustum, read after the camera has moved this frame (the last process priority), and the glow
///   pass, which renders with a copy of the same camera; no reflection or other viewport looks at the field;
/// - and, for a model that casts the sun's shadow while the sun casts, the sphere swept along the light down to the lowest point
///   the view can show within the shadow distance, so a shadow that falls on screen keeps its caster moving.
///
/// The time owed is the process delta of every frame the player was stopped while it would otherwise have run (its parent can
/// process: a hidden FieldProps root and a paused tree are already accounted for by their own code). Advance applies the
/// player's speed scale itself, as its own processing does.
/// </summary>
public sealed partial class OffscreenAnimation : Node
{
    sealed class Entry
    {
        public AnimationPlayer Player;
        public Node3D Space;   // the model node the reach is measured in
        public Node Parent;    // the player's parent: whether the player would have processed this frame
        public float Reach;    // in Space's units, around its origin
        public bool Casts;
        public bool Paused;
        public bool Started;   // a sequence started while stopped: its first frame takes no time (see Played)
        public double Owed;
        public Func<bool> MayStop;   // a live npc's: false keeps it running whether seen or not
        public bool PoseFree;        // its clips move no bone (a baked body draws its pose from the clock): stops seen or not
        public bool Far;             // stopped as seen but far: its pose is updated once per SkipInterval
        public double Since;         // the time since its last far update (CMeshUpdateGate m_fLast)
        public Vector3 At;           // where Seen found its model node this frame
        public float Phase;          // [0, 1): the share of the interval already counted when it turns far (spreads the updates)
    }

    readonly List<Entry> entries = new();
    int added;   // players registered so far: the next one's phase
    readonly Dictionary<AnimationPlayer, Entry> byPlayer = new();
    // the gate each registered player is in, for reads that hold only the skeleton (SettleSkeleton)
    static readonly ConditionalWeakTable<AnimationPlayer, OffscreenAnimation> gateOf = new();
    static readonly NodePath PlayerPath = "AnimationPlayer";

    /// <summary>The field's sun; its shadow keeps casters on screen moving while it casts.</summary>
    public DirectionalLight3D Sun;

    /// <summary>False keeps every player running (the --animate-offscreen switch, for A/B proofs).</summary>
    public bool Enabled = true;

    /// <summary>Players registered and how many are stopped now (for logs and checks); of those, how many are seen but far.</summary>
    public int Count;
    public int PausedCount;
    public int FarCount;

    /// <summary>The far gate: the interval of a far player's updates (1 / SkipFrameGameObject; the ctor's 60 per second when that
    /// is not positive) and the distance it starts at (SkipFrameDistanceGameObject), in world units.</summary>
    public float SkipInterval = 0.2f;
    public float SkipDistance = 2000f;

    /// <summary>Sets the far gate's interval and distance from the client constants (GameObject's ctor, gameobject.cpp:202-206).</summary>
    public void SkipFrom(float rate, float distance)
    {
        SkipInterval = 1f / (rate > 0 ? rate : 60f);
        SkipDistance = distance;
    }

    /// <summary>Where far is measured from (the camera's target, null without one: every seen player runs).</summary>
    public Func<Vector3?> Focus;

    /// <summary>The field's isNoSkipFrame negated (WorldService::FUN_141bbc4e0) and the test class's switch: false keeps far players
    /// updating every frame.</summary>
    public bool SkipFar = true;

    /// <summary>A cut scene is the current sub scene (UISceneGameCinematicCutScene vfunc_48 / vfunc_49 turn the gates off and on,
    /// uiscenegame.cpp:780,793): far players update every frame meanwhile.</summary>
    public Func<bool> InCutScene;

    /// <summary>The next registered player's phase: the golden ratio's multiples spread any run of players evenly over the
    /// interval (12 players at 5 per second and 60 frames: at most 2 update on one frame).</summary>
    float NextPhase() { double v = added++ * 0.6180339887498949; return (float)(v - Math.Floor(v)); }

    // the frame times summed in Since fall short of the interval by rounding (twelve 1/60 s steps below 0.2f)
    const double Eps = 1e-6;

    /// <summary>Whether <paramref name="player"/> is stopped as seen but far (for checks).</summary>
    public bool IsFar(AnimationPlayer player) => player != null && byPlayer.TryGetValue(player, out var e) && e.Far;

    /// <summary>Whether <paramref name="player"/> is registered, stopped now, and its reach with the margins (for checks).</summary>
    public bool Has(AnimationPlayer player) => player != null && byPlayer.ContainsKey(player);
    public bool IsPaused(AnimationPlayer player) => player != null && byPlayer.TryGetValue(player, out var e) && e.Paused;
    public float RadiusOf(AnimationPlayer player) => player != null && byPlayer.TryGetValue(player, out var e) ? e.Reach : 0;

    /// <summary>Extra room around every reach and every frustum plane, in world units.</summary>
    public const float Margin = 50f;

    public OffscreenAnimation()
    {
        Name = "OffscreenAnimation";
        ProcessPriority = int.MaxValue;   // after the field camera has moved (Field._Process) and after the players have run
    }

    /// <summary>Registers a player whose model node is <paramref name="space"/>, with that model's reach (<see cref="Reach"/>).</summary>
    public void Add(AnimationPlayer player, Node3D space, float reach)
    {
        if (player == null || space == null || byPlayer.ContainsKey(player) || !PoseOnly(player)) return;
        var e = new Entry { Player = player, Space = space, Parent = player.GetParent(), Reach = reach * 1.1f + Margin, Casts = Casts(space), Phase = NextPhase() };
        entries.Add(e);
        byPlayer[player] = e;
        gateOf.AddOrUpdate(player, this);
        Count = entries.Count;
    }

    /// <summary>Registers a live npc's player, which may hold sequences with signal listeners and text keys: it stops only while
    /// unseen and <paramref name="mayStop"/> says its pose is the only thing its clock drives until the next play, seek or read,
    /// each of which <see cref="Settle"/>s it first. <paramref name="poseFree"/>: its clips move no bone (a baked body,
    /// <see cref="BakedPlayer"/>), so it stops on screen too whenever <paramref name="mayStop"/> allows.</summary>
    public void AddLive(AnimationPlayer player, Node3D space, float reach, Func<bool> mayStop, bool poseFree = false)
    {
        if (player == null || space == null || mayStop == null || byPlayer.ContainsKey(player)) return;
        var e = new Entry { Player = player, Space = space, Parent = player.GetParent(), Reach = reach * 1.1f + Margin, Casts = Casts(space), MayStop = mayStop, PoseFree = poseFree, Phase = NextPhase() };
        entries.Add(e);
        byPlayer[player] = e;
        gateOf.AddOrUpdate(player, this);
        Count = entries.Count;
    }

    /// <summary>A registered player's clips now move no bone (its body moved to the baked route after it was registered).</summary>
    public void SetPoseFree(AnimationPlayer player)
    {
        if (player != null && byPlayer.TryGetValue(player, out var e)) e.PoseFree = true;
    }

    /// <summary>Makes a registered player's reach at least <paramref name="reach"/> for <paramref name="anim"/>, a sequence it
    /// now plays. A sequence with more than pose tracks takes the player out for good (it runs every frame again).</summary>
    public void Widen(AnimationPlayer player, float reach, Godot.Animation anim)
    {
        if (player == null || !byPlayer.TryGetValue(player, out var e)) return;
        if (anim != null && !PoseOnly(anim))
        {
            Settle(player);
            player.ProcessMode = ProcessModeEnum.Inherit;
            entries.Remove(e);
            byPlayer.Remove(player);
            gateOf.Remove(player);
            Count = entries.Count;
            return;
        }
        e.Reach = Math.Max(e.Reach, reach * 1.1f + Margin);
    }

    static readonly StringName[] Signals =
    [
        AnimationMixer.SignalName.AnimationFinished, AnimationMixer.SignalName.AnimationStarted,
        AnimationMixer.SignalName.MixerApplied, AnimationMixer.SignalName.MixerUpdated,
        AnimationPlayer.SignalName.AnimationChanged, AnimationPlayer.SignalName.CurrentAnimationChanged,
    ];

    /// <summary>True when only the drawn pose depends on the player's clock: every track of every sequence it holds moves a
    /// node or a blend shape (no method, audio, value, bezier or sub-animation track: text keys and sounds), and nothing
    /// listens to its play signals. Only such a player may stop; anything else keeps running. Called once per player at the
    /// field load.</summary>
    public static bool PoseOnly(AnimationPlayer player)
    {
        foreach (var sig in Signals)
            if (player.GetSignalConnectionList(sig).Count > 0) return false;
        foreach (var lib in player.GetAnimationLibraryList())
        {
            var l = player.GetAnimationLibrary(lib);
            foreach (var name in l.GetAnimationList())
                if (!PoseOnly(l.GetAnimation(name))) return false;
        }
        return true;
    }

    /// <summary>True when every track of <paramref name="anim"/> moves a node or a blend shape, or sets a mesh's sequence
    /// alpha or flip index (ModelBuilder.SeqAlphaProperty, SeqFlipBaseProperty, SeqFlipGlowProperty), which only the drawn
    /// mesh reads.</summary>
    public static bool PoseOnly(Godot.Animation anim)
    {
        int n = anim.GetTrackCount();
        for (int i = 0; i < n; i++)
        {
            var type = anim.TrackGetType(i);
            if (type is Godot.Animation.TrackType.Position3D or Godot.Animation.TrackType.Rotation3D
                or Godot.Animation.TrackType.Scale3D or Godot.Animation.TrackType.BlendShape) continue;
            if (type == Godot.Animation.TrackType.Value)
            {
                using var path = anim.TrackGetPath(i);      // a new tracked NodePath each call: let go here, not by the finalizer
                var sub = path.GetConcatenatedSubNames();
                if (sub is ModelBuilder.SeqAlphaProperty or ModelBuilder.SeqFlipBaseProperty or ModelBuilder.SeqFlipGlowProperty) continue;
            }
            return false;
        }
        return true;
    }

    // per model, by sequence (the model itself for its rest pose): reference keys only, so no new generic code is built
    readonly Dictionary<ModelData, Dictionary<object, float>> reaches = new();

    /// <summary><see cref="Reach"/>, once per model and sequence in the field.</summary>
    public float ReachOf(ModelData md, KfAnimation kf)
    {
        if (!reaches.TryGetValue(md, out var bySeq)) reaches[md] = bySeq = new Dictionary<object, float>();
        object key = (object)kf ?? md;
        if (!bySeq.TryGetValue(key, out float r)) bySeq[key] = r = Reach(md, kf);
        return r;
    }

    /// <summary>Before anything plays, seeks or reads a registered player: pays the time it owes, so the change starts from the
    /// pose continuous playback would have reached. It stays stopped if it is still unseen.</summary>
    public void Settle(AnimationPlayer player)
    {
        if (player != null && byPlayer.TryGetValue(player, out var e) && e.Owed > 0)
        {
            double owed = e.Owed;
            e.Owed = 0;
            e.Player.Advance(owed);
        }
    }

    /// <summary>Before a one-time read of <paramref name="sk"/>'s bones (an effect placed at a bone's frame once): settles the
    /// model's player beside it, and the player of the nif's own controllers (<see cref="FreeControllers.Of"/>), when a gate
    /// holds them, so the read sees the pose continuous playback would have reached.</summary>
    public static void SettleSkeleton(Skeleton3D sk)
    {
        var model = sk?.GetParent();
        if (model?.GetNodeOrNull<AnimationPlayer>(PlayerPath) is { } p && gateOf.TryGetValue(p, out var g)) g.Settle(p);
        if (FreeControllers.Of(model) is { } own && gateOf.TryGetValue(own, out var og)) og.Settle(own);
        BakedPlayer.Pose(sk);   // a baked body's skeleton holds no pose of its own: the bake's at the clock
    }

    /// <summary>Before a live npc's player plays or seeks (<see cref="AddLive"/>): pays the time it owes and lets it run again
    /// from this frame, so it takes a new sequence's start frame itself, as a running player does. Its MayStop holds it
    /// running past the change; the next pass stops it again only once that test allows.</summary>
    public void Wake(AnimationPlayer player)
    {
        if (player == null || !byPlayer.TryGetValue(player, out var e)) return;
        Settle(player);
        if (!e.Paused) return;
        e.Paused = false;
        e.Started = false;
        e.Far = false;
        e.Player.ProcessMode = ProcessModeEnum.Inherit;
        PausedCount--;
    }

    /// <summary>After a stopped player starts a sequence without seeking (Play alone): the player's first frame of a newly
    /// started sequence takes no time, so the next frame it would have run is not owed. A Seek with update spends that first
    /// frame at once, so it needs no call. The change is taken to come before the players run in the frame, as the live
    /// session's packets do (it processes before the field scene).</summary>
    public void Played(AnimationPlayer player)
    {
        if (player != null && byPlayer.TryGetValue(player, out var e) && e.Paused) e.Started = true;
    }

    /// <summary>A player leaves the scene (e.g. a removed or rotated placed prop): drop it immediately instead of
    /// waiting for QueueFree so _Process never reads GlobalTransform on a detached node.</summary>
    public void Remove(AnimationPlayer player)
    {
        if (player == null || !byPlayer.Remove(player, out var e)) return;
        if (e.Paused) PausedCount--;
        entries.Remove(e);
        gateOf.Remove(player);
        Count = entries.Count;
    }

    /// <summary>Takes every player under <paramref name="model"/> out of the gate it is in, running again with the time it owed
    /// paid: the model goes to a window's own view, whose camera sees it whatever the field's does.</summary>
    public static void Release(Node model)
    {
        if (model is AnimationPlayer p && gateOf.TryGetValue(p, out var g))
        {
            g.Settle(p);
            p.ProcessMode = ProcessModeEnum.Inherit;
            g.Remove(p);
        }
        int c = model.GetChildCount();
        for (int i = 0; i < c; i++) Release(model.GetChild(i));
    }

    static bool Casts(Node n)
    {
        if (n is GeometryInstance3D g && g.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off) return true;
        int c = n.GetChildCount();
        for (int i = 0; i < c; i++) if (Casts(n.GetChild(i))) return true;
        return false;
    }

    /// <summary>A plane as n.p + D &gt;= 0 inside, |n| = 1 (fields only: no accessors to build).</summary>
    struct Half
    {
        public Vector3 N;
        public float D;
    }

    // the view's planes and the shadow test's
    readonly Half[] view = new Half[5];
    readonly Half[] shade = new Half[5];

    public override void _Process(double delta)
    {
        if (entries.Count == 0) return;
        var cam = GetViewport()?.GetCamera3D();
        bool haveView = Enabled && cam != null && Planes(cam);
        // the far gate's focus, read once a frame; none while the gate is off
        Vector3 focus = default;
        bool skip = false;
        if (Enabled && SkipFar && SkipDistance > 0 && InCutScene?.Invoke() != true && Focus?.Invoke() is { } f) { focus = f; skip = true; }
        float farSq = SkipDistance * SkipDistance;
        bool shadows = haveView && Sun != null && IsInstanceValid(Sun) && Sun.ShadowEnabled && Sun.IsVisibleInTree();
        Vector3 dir = shadows ? -Sun.GlobalBasis.Z.Normalized() : default;   // where the light travels
        int paused = 0, far = 0;
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var e = entries[i];
            if (!IsInstanceValid(e.Player) || !IsInstanceValid(e.Space))
            {
                byPlayer.Remove(e.Player);
                entries.RemoveAt(i);
                gateOf.Remove(e.Player);
                Count = entries.Count;
                continue;
            }
            // this frame's time, which a stopped player did not take
            if (e.Paused && e.Parent.CanProcess())
            {
                if (e.Started) e.Started = false;   // the frame a started sequence would have spent at its start
                else e.Owed += delta;
            }
            bool held = e.MayStop != null && !e.MayStop();
            bool seen = held || ((!e.PoseFree || !Enabled) && (!haveView || Seen(e, shadows, dir)));
            if (seen && !held && skip && !e.PoseFree && (haveView || e.Space.IsInsideTree())   // Seen checked it with a view
                && (haveView ? e.At : e.Space.GlobalPosition).DistanceSquaredTo(focus) >= farSq)   // Seen read At when there is a view
            {
                // seen but far: stopped, its pose updated once per interval
                if (!e.Paused)
                {
                    e.Paused = true;   // it has run this frame: that is its update (m_fLast = now)
                    e.Player.ProcessMode = ProcessModeEnum.Disabled;
                    e.Since = e.Phase * SkipInterval;   // the next one within an interval, spread by its phase
                }
                else if (!e.Far || (e.Parent.CanProcess() && (e.Since += delta) >= SkipInterval - Eps))
                {
                    // the interval is up, or it was unseen until now (its pose is the one it left the view with): update now
                    double owed = e.Owed;
                    e.Owed = 0;
                    e.Started = false;
                    e.Since = e.Far ? 0 : e.Phase * SkipInterval;
                    e.Player.Advance(owed);
                }
                e.Far = true;
                paused++;
                far++;
                continue;
            }
            e.Far = false;
            if (seen && e.Paused)
            {
                e.Paused = false;
                e.Player.ProcessMode = ProcessModeEnum.Inherit;
                double owed = e.Owed;
                e.Owed = 0;
                e.Started = false;
                e.Player.Advance(owed);   // even 0: a sequence started while stopped takes its start frame here, as it would have
            }
            else if (!seen && !e.Paused)
            {
                e.Paused = true;   // it has run this frame already; it is stopped from the next
                e.Player.ProcessMode = ProcessModeEnum.Disabled;
            }
            if (e.Paused) paused++;
        }
        PausedCount = paused;
        FarCount = far;
    }

    float shadowFloor;   // the lowest world height the view shows within the shadow distance
    // the view's corners at the near plane, the far plane and the shadow distance (left top, right top, right bottom, left bottom)
    readonly Vector3[] nearAt = new Vector3[4], farAt = new Vector3[4], shadowAt = new Vector3[4];

    /// <summary>The camera's side and far planes from its corner rays (perspective or orthogonal), and the shadow test's
    /// (the side planes and the shadow distance). False when the view is degenerate.</summary>
    bool Planes(Camera3D cam)
    {
        var size = GetViewport().GetVisibleRect().Size;
        if (size.X < 1 || size.Y < 1) return false;
        float near = cam.Near, far = cam.Far;
        float shadowFar = Sun != null && IsInstanceValid(Sun) ? Math.Min(far, Sun.DirectionalShadowMaxDistance) : far;
        for (int i = 0; i < 4; i++)
        {
            var px = i == 0 ? Vector2.Zero : i == 1 ? new Vector2(size.X, 0) : i == 2 ? size : new Vector2(0, size.Y);
            nearAt[i] = cam.ProjectPosition(px, near);
            farAt[i] = cam.ProjectPosition(px, far);
            shadowAt[i] = cam.ProjectPosition(px, shadowFar);
        }
        var inside = Vector3.Zero;
        for (int i = 0; i < 4; i++) inside += nearAt[i] + farAt[i];
        inside /= 8;
        // the side planes through each near edge and the far corner beyond its end, then the far plane
        for (int i = 0; i < 5; i++)
        {
            Vector3 a = i < 4 ? nearAt[i] : farAt[0], b = i < 4 ? nearAt[(i + 1) & 3] : farAt[1], c = i < 4 ? farAt[(i + 1) & 3] : farAt[2];
            var n = (b - a).Cross(c - a);
            float len = n.Length();
            if (!(len > 1e-9f)) return false;
            n /= len;
            if (n.Dot(inside - a) < 0) n = -n;
            view[i] = new Half { N = n, D = -n.Dot(a) };
        }
        for (int i = 0; i < 4; i++) { view[i].D += Margin; shade[i] = view[i]; }
        view[4].D += Margin;
        // the shadow distance: Godot draws the sun's shadow within that view depth
        var fwd = -cam.GlobalBasis.Z.Normalized();
        var eye = cam.GlobalPosition;
        shade[4] = new Half { N = -fwd, D = fwd.Dot(eye) + shadowFar + Margin };
        // the lowest visible receiver: the near corners and the corners at the shadow distance
        float floor = float.MaxValue;
        for (int i = 0; i < 4; i++) floor = Math.Min(floor, Math.Min(nearAt[i].Y, shadowAt[i].Y));
        shadowFloor = floor - Margin;
        return true;
    }

    bool Seen(Entry e, bool shadows, Vector3 dir)
    {
        if (!e.Space.IsInsideTree() || !e.Space.IsVisibleInTree()) return false;
        var t = e.Space.GlobalTransform;
        var c = t.Origin;
        e.At = c;
        var b = t.Basis;
        float scale = Math.Max(b.Column0.Length(), Math.Max(b.Column1.Length(), b.Column2.Length()));
        float r = e.Reach * scale;
        bool inView = true;
        for (int i = 0; i < 5; i++)
            if (view[i].N.Dot(c) + view[i].D < -r) { inView = false; break; }
        if (inView) return true;
        if (!shadows || !e.Casts) return false;
        // the sphere swept along the light until it is below the lowest receiver the view shows
        float down = -dir.Y;
        float len = down > 1e-3f ? Math.Max(0, (c.Y + r - shadowFloor) / down) : 1e7f;
        for (int i = 0; i < 5; i++)
        {
            float d0 = shade[i].N.Dot(c) + shade[i].D;
            float d1 = d0 + len * shade[i].N.Dot(dir);
            if (Math.Max(d0, d1) < -r) return false;
        }
        return true;
    }

    /// <summary>
    /// The radius around the model's scene root that holds every vertex of <paramref name="md"/> at every pose
    /// <paramref name="kf"/> gives (null: the rest pose). A bound, not the exact hull: a bone's distance from the root is at most
    /// its parent's plus the parent's scale times its own translation, whatever the rotations; a vertex's at most its bone's plus
    /// the bone's scale times the vertex's distance in that bone's space. The keys are sampled at 60 per second, and the caller
    /// adds a tenth for what lies between samples.
    /// </summary>
    public static float Reach(ModelData md, KfAnimation kf)
    {
        int nb = md.Bones.Count;
        var reach = new double[nb];   // the bone origin's furthest distance from the scene root
        var scale = new double[nb];   // the bone's largest accumulated scale
        int nfr = kf == null ? 1 : Math.Max(2, (int)Math.Round(kf.Duration * 60) + 1);
        for (int i = 0; i < nb; i++)   // parents come before children in the bone list
        {
            var bone = md.Bones[i];
            var rt = bone.Rest.T;
            double t = Math.Sqrt(rt.X * rt.X + rt.Y * rt.Y + rt.Z * rt.Z), s = bone.Rest.S;
            KfChannel ch = null;
            kf?.Channels.TryGetValue(bone.Name, out ch);
            Widen(ch, kf, nfr, ref t, ref s);
            int p = bone.Parent;
            double pr = p >= 0 && p < i ? reach[p] : 0, ps = p >= 0 && p < i ? scale[p] : 1;
            reach[i] = pr + ps * t;
            scale[i] = ps * s;
        }
        double best = 0;
        foreach (var m in md.Meshes)
        {
            double v = MeshExtent(m);
            if (m.Skinned && m.SkinBinds != null)
            {
                for (int bi = 0; bi < nb; bi++)   // the binds of the model's bones, by lookup as ModelBuilder reads them
                {
                    if (!m.SkinBinds.TryGetValue(bi, out var bind)) continue;
                    var tt = bind.T;
                    double bt = Math.Sqrt(tt.X * tt.X + tt.Y * tt.Y + tt.Z * tt.Z), bs = bind.S > 0 ? bind.S : 1;
                    // the vertex in the bone's bind space, whichever way the bind maps
                    double local = Math.Max((v + bt) / bs, v * bs + bt);
                    best = Math.Max(best, reach[bi] + scale[bi] * local);
                }
            }
            else
            {
                var lt = m.Local.T;
                double t = Math.Sqrt(lt.X * lt.X + lt.Y * lt.Y + lt.Z * lt.Z), s = m.Local.S;
                KfChannel ch = null;
                if (m.Name != null) kf?.Channels.TryGetValue(m.Name, out ch);
                Widen(ch, kf, nfr, ref t, ref s);
                double own = t + s * v;
                int pb = m.ParentBone;
                best = Math.Max(best, pb >= 0 && pb < nb ? reach[pb] + scale[pb] * own : own);
            }
        }
        return (float)best;
    }

    static void Widen(KfChannel ch, KfAnimation kf, int nfr, ref double t, ref double s)
    {
        if (ch == null || kf == null) return;
        for (int f = 0; f < nfr; f++)
        {
            double time = nfr < 2 ? 0 : kf.Duration * f / (nfr - 1);
            if (ch.T != null) { var v = ch.T(time); t = Math.Max(t, Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z)); }
            if (ch.S != null) s = Math.Max(s, Math.Abs(ch.S(time)));
        }
    }

    /// <summary>The furthest point of the mesh from its own origin: its positions, a billboard's turn and a morph's targets.</summary>
    static double MeshExtent(ModelMesh m)
    {
        double v = 0;
        var p = m.Positions;
        if (p != null)
            for (int i = 0; i + 2 < p.Length; i += 3)
                v = Math.Max(v, Math.Sqrt((double)p[i] * p[i] + (double)p[i + 1] * p[i + 1] + (double)p[i + 2] * p[i + 2]));
        if (m.Bound is { Length: >= 4 } b)
            v = Math.Max(v, Math.Sqrt((double)b[0] * b[0] + (double)b[1] * b[1] + (double)b[2] * b[2]) + Math.Abs(b[3]));
        // the furthest corner of the morph targets' box and of the billboard's turned box
        for (int k = 0; k < 2; k++)
        {
            Aabb a;
            if (k == 0) { if (m.Morph == null || p == null) continue; a = ModelBuilder.MorphAabb(p, m.Morph); }
            else { if (m.Billboard < 0) continue; a = ModelBuilder.BillboardAabb(m); }
            var lo = a.Position; var hi = a.End;
            double x = Math.Max(Math.Abs(lo.X), Math.Abs(hi.X)), y = Math.Max(Math.Abs(lo.Y), Math.Abs(hi.Y)), z = Math.Max(Math.Abs(lo.Z), Math.Abs(hi.Z));
            v = Math.Max(v, Math.Sqrt(x * x + y * y + z * z));
        }
        return v;
    }

}
