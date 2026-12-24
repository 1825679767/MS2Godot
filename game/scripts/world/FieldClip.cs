using Godot;
using Ms2.Formats.World;
using Ms2Godot.Net;

namespace Ms2Godot.World;

/// <summary>
/// The distance rule of the field's effect entities (<see cref="ClipRange"/>): the ones with a ClippingDistance show while
/// they are near enough to the camera and are otherwise hidden and not run, on top of what else shows or hides them (a
/// portal's flag, a trigger, the night). Their sounds are entities of their own, which the rule does not touch.
/// <para>
/// The client goes through 1/60 of the near list and 1/300 of the far one a tick, so an effect of its may come and go up to a
/// few seconds late, and it does hide the ones out of the camera's view too; here every entity is tested every frame (57 on
/// the map with the most, no allocation) and the engine leaves out what is out of view. One that shows is hidden a little past
/// its border (<see cref="ClipRange.Margin"/>), so a camera that wavers there does not make it flicker. The client's rule also shows an
/// entity again that something else hid; here both must hold.
/// </para>
/// <para>
/// Shown again, an effect stands where the time it was hidden puts it: its controllers run on the scene's time, and its
/// emitters make the particles of the gap at their ages (NiPSEmitParticlesCtlr::Update, NiPSEmitter.cpp:134-143). That costs a
/// few steps, so at most <see cref="ShowsPerFrame"/> come back on one frame (a jump across the field).
/// </para>
/// </summary>
public sealed partial class FieldClip : Node
{
    public const int ShowsPerFrame = 4;

    sealed class Entry
    {
        public Vector3 At;
        public float Own;
        public Node3D[] Effects;
        public FieldEntity Prop;     // drawn by world/FieldProps; null: not
        public bool Clipped;
        public double Since;
    }

    readonly List<Entry> entries = new();
    readonly FieldProps props;
    readonly Func<Camera3D> camera;
    readonly Func<float> fov;
    readonly Func<int> state;
    double clock;

    /// <summary>The entities under the rule, and how many it hides now.</summary>
    public int Count => entries.Count;
    public int Hidden { get; private set; }
    /// <summary>For the checks: the particle systems of the hidden effects, the last change's distance and border, and the rule
    /// switched off.</summary>
    internal int HiddenSystems { get { int n = 0; foreach (var e in entries) if (e.Clipped) foreach (var fx in e.Effects) if (fx is EffectInstance ei) n += ei.SystemCount; return n; } }
    internal float LastChange, LastBorder;
    internal bool Off;

    /// <param name="fov">The current camera mode's fov in degrees.</param>
    /// <param name="state">The own player's state id.</param>
    public FieldClip(FieldProps props, Func<Camera3D> camera, Func<float> fov, Func<int> state)
    {
        Name = "FieldClip";
        (this.props, this.camera, this.fov, this.state) = (props, camera, fov, state);
        SetProcess(false);
    }

    /// <summary>Puts an entity with a ClippingDistance under the rule: its effects, and its node in world/FieldProps when
    /// <paramref name="prop"/>.</summary>
    public void Add(FieldEntity e, IEnumerable<Node3D> effects, bool prop)
    {
        float own = e.ClippingDistance;
        var fx = effects.ToArray();
        if (own <= 0 || fx.Length == 0 && !prop) return;
        entries.Add(new Entry { At = FieldBuilder.ToGodotPoint(e.Position), Own = own, Effects = fx, Prop = prop ? e : null });
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        Advance(delta);
        if (camera() is not { } cam) return;
        Step(cam.GlobalPosition, ClipRange.Limit(fov(), state()));
    }

    /// <summary>The time the hidden ones miss goes on.</summary>
    internal void Advance(double delta) => clock += delta;

    /// <summary>One pass over the entities for a camera at <paramref name="from"/>.</summary>
    internal void Step(Vector3 from, float limit)
    {
        int shows = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            bool clip = !Off && !ClipRange.Shown(e.Own, limit, from.DistanceSquaredTo(e.At), !e.Clipped);
            if (clip == e.Clipped || !clip && ++shows > ShowsPerFrame) continue;
            e.Clipped = clip;
            (LastChange, LastBorder) = (from.DistanceTo(e.At), Math.Min(e.Own, limit));
            Hidden += clip ? 1 : -1;
            double missed = clip ? 0 : clock - e.Since;
            if (clip) e.Since = clock;
            foreach (var fx in e.Effects) FieldEffects.Clip(fx, clip, missed);
            if (e.Prop != null) props.SetClipped(e.Prop, clip);
        }
    }
}
