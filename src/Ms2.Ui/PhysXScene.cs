using System.Numerics;

namespace Ms2.Ui;

/// <summary>
/// The client's PhysX values (its runtime, PhysXCore64.dll, is PhysX 2.8.4.6) for the field's rigid bodies (the vibrate debris, MakePhysxActor entityvibrator.cpp:355-425,
/// and the npc death push box, CNpc::MakeDeadPhysXActor :1695-1789), in the field's units (1 unit = 1 cm; the client's
/// PhysX runs in metres, its positions scaled by 0.01). Neither body sets its solver count or sleep values, so the
/// NxBodyDesc::setToDefault values hold (NxBodyDesc.h:361-372); the SDK has only NX_BOUNCE_THRESHOLD set (ms2.cpp:1077) and
/// the shapes keep their default skin width. game/project.godot's [physics] section carries these for GodotPhysics3D, whose
/// own defaults are in metres.
/// </summary>
public static class PhysXScene
{
    /// <summary>The field's units per PhysX metre.</summary>
    public const float UnitsPerMetre = 100f;

    /// <summary>NxBodyDesc::solverIterationCount's default 4 (NxBodyDesc.h:370): physics/3d/solver/solver_iterations.</summary>
    public const int SolverIterations = 4;

    /// <summary>NX_SKIN_WIDTH's default 0.025 m (Nxp.h NxParameter; the client never sets it, nor a shape's skinWidth): the
    /// depth two shapes may sink into each other before the solver pushes them apart, physics/3d/solver/
    /// contact_max_allowed_penetration.</summary>
    public const float SkinWidth = 0.025f * UnitsPerMetre;

    /// <summary>GodotPhysics3D's contact recycle radius (0.01 m) and largest separation of a kept contact (0.05 m), which have
    /// no PhysX 2.8 value: the engine's metre defaults in the field's units.</summary>
    public const float ContactRecycleRadius = 0.01f * UnitsPerMetre, ContactMaxSeparation = 0.05f * UnitsPerMetre;

    /// <summary>
    /// The body's sleep test: NX_BF_ENERGY_SLEEP_TEST is in NxBodyDesc's default flags (NxBodyDesc.h:371) with
    /// sleepEnergyThreshold -1, the default 0.005 (:288-300), so the velocity thresholds (NX_DEFAULT_SLEEP_LIN_VEL_SQUARED,
    /// NX_DEFAULT_SLEEP_ANG_VEL_SQUARED, which "only make sense when NX_BF_ENERGY_SLEEP_TEST is not set") are not used. The
    /// energy is the mass-normalised kinetic energy (m²/s²), here in units²/s².
    /// </summary>
    public const float SleepEnergy = 0.005f * UnitsPerMetre * UnitsPerMetre;

    /// <summary>The speed under which a body that does not turn is below <see cref="SleepEnergy"/> (0.1 m/s):
    /// physics/3d/sleep_threshold_linear. The angular threshold stays Godot's 8° (0.14 rad/s), the speed of a turn whose
    /// energy reaches the limit for a box about 1.5 m across, and NX_DEFAULT_SLEEP_ANG_VEL's own 0.14.</summary>
    public const float SleepSpeed = 0.1f * UnitsPerMetre;   // 0.5 * SleepSpeed² = SleepEnergy

    /// <summary>NxBodyDesc::wakeUpCounter's default 20 * 0.02 s (NxBodyDesc.h:361): how long a body stays under the sleep
    /// test before it sleeps, physics/3d/time_before_sleep; in ms for the release tests.</summary>
    public const float WakeSeconds = 20f * 0.02f;
    public const uint WakeMs = 400;

    /// <summary>NX_BOUNCE_THRESHOLD as the client sets it, -10 m/s (MS2::RegisterServices, ms2.cpp:1077; the SDK default is
    /// -2): a contact closing slower than this does not bounce. GodotPhysics3D has no such threshold (every contact bounces
    /// by its restitution), so the body's bounce is set to 0 while no point of it can close this fast
    /// (<see cref="MayBounce"/>).</summary>
    public const float BounceThreshold = 10f * UnitsPerMetre;

    /// <summary>
    /// True when a box of <paramref name="halfExtents"/> (units) moving at <paramref name="velocity"/> (units/s) and turning
    /// at <paramref name="spin"/> (rad/s, the box's own axes) is under <see cref="SleepEnergy"/>: 0.5 * (v² + w·(I/m)w),
    /// with a solid box's I/m = (b² + c²) / 3 about each axis from the other two half extents.
    /// </summary>
    public static bool Sleepy(Vector3 velocity, Vector3 spin, Vector3 halfExtents)
    {
        var h2 = halfExtents * halfExtents;
        float turn = spin.X * spin.X * (h2.Y + h2.Z) + spin.Y * spin.Y * (h2.X + h2.Z) + spin.Z * spin.Z * (h2.X + h2.Y);
        return 0.5f * (velocity.LengthSquared() + turn / 3f) < SleepEnergy;
    }

    /// <summary>
    /// True when a contact of the body may close at <see cref="BounceThreshold"/> or more before its pose is read again: its
    /// <paramref name="speed"/> (units/s), plus its <paramref name="spin"/> (rad/s) times the <paramref name="reach"/> from
    /// its centre to its farthest point, plus what <paramref name="gravityGain"/> (units/s) may add before the next read
    /// (<see cref="GravityGain"/>).
    /// The test is per body, an upper bound on any one contact's closing speed: GodotPhysics3D has one bounce value per body,
    /// not per contact. So a body sliding fast along the floor keeps its bounce on though it closes on the floor slowly, and
    /// two bodies that close on each other at the threshold while each moves slower than it do not bounce.
    /// </summary>
    public static bool MayBounce(float speed, float spin, float reach, float gravityGain) =>
        speed + spin * reach + gravityGain >= BounceThreshold;

    /// <summary>
    /// What <paramref name="gravity"/> (units/s², down) adds to a body's speed over the most physics steps one rendered frame
    /// runs (<paramref name="maxSteps"/>, Engine.MaxPhysicsStepsPerFrame, at <paramref name="ticksPerSecond"/>): the reads
    /// run once a rendered frame, so a hitch's steps all pass before the next one. The field's 4000 units/s² over 8 steps at
    /// 60 Hz is 533 units/s, under <see cref="BounceThreshold"/>: a resting body keeps its bounce off.
    /// </summary>
    public static float GravityGain(float gravity, int maxSteps, int ticksPerSecond) =>
        ticksPerSecond > 0 ? gravity * Math.Max(maxSteps, 1) / ticksPerSecond : 0f;
}
