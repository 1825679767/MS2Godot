using System.Globalization;
using System.Numerics;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The client's PhysX 2.8 body and scene values in the field's units, and the project's physics settings that carry
/// them (GodotPhysics3D's own defaults are in metres).</summary>
public class PhysXSceneTests
{
    static string ProjectPhysics(string key)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "game", "project.godot"))) dir = dir.Parent;
        if (dir == null) Assert.Ignore("no game/project.godot above the tests");
        bool inPhysics = false;
        foreach (var line in File.ReadAllLines(Path.Combine(dir.FullName, "game", "project.godot")))
        {
            if (line.StartsWith('[')) inPhysics = line == "[physics]";
            else if (inPhysics && line.StartsWith(key + "=")) return line[(key.Length + 1)..];
        }
        return null;
    }

    static float Float(string key) => float.Parse(ProjectPhysics(key) ?? "NaN", CultureInfo.InvariantCulture);

    [Test]
    public void TheProjectCarriesThePhysXValuesInCentimetres()
    {
        Assert.That(ProjectPhysics("3d/solver/solver_iterations"), Is.EqualTo(PhysXScene.SolverIterations.ToString()));
        Assert.That(Float("3d/solver/contact_max_allowed_penetration"), Is.EqualTo(PhysXScene.SkinWidth).Within(1e-4f));
        Assert.That(Float("3d/solver/contact_recycle_radius"), Is.EqualTo(PhysXScene.ContactRecycleRadius).Within(1e-4f));
        Assert.That(Float("3d/solver/contact_max_separation"), Is.EqualTo(PhysXScene.ContactMaxSeparation).Within(1e-4f));
        Assert.That(Float("3d/sleep_threshold_linear"), Is.EqualTo(PhysXScene.SleepSpeed).Within(1e-4f));
        Assert.That(Float("3d/time_before_sleep"), Is.EqualTo(PhysXScene.WakeSeconds).Within(1e-4f));
        Assert.That(ProjectPhysics("3d/sleep_threshold_angular"), Is.Null, "the angular threshold stays Godot's 8 degrees");
        Assert.That(ProjectPhysics("3d/solver/default_contact_bias"), Is.Null);
    }

    [Test]
    public void TheValuesAreTheSdkDefaultsScaled()
    {
        Assert.That(PhysXScene.SkinWidth, Is.EqualTo(2.5f).Within(1e-4f));          // NX_SKIN_WIDTH 0.025 m
        Assert.That(PhysXScene.SleepEnergy, Is.EqualTo(50f).Within(1e-3f));        // sleepEnergyThreshold 0.005 m²/s²
        Assert.That(0.5f * PhysXScene.SleepSpeed * PhysXScene.SleepSpeed, Is.EqualTo(PhysXScene.SleepEnergy).Within(1e-3f));
        Assert.That(PhysXScene.WakeSeconds * 1000f, Is.EqualTo(PhysXScene.WakeMs).Within(1e-3f));
        Assert.That(PhysXScene.BounceThreshold, Is.EqualTo(1000f));                  // NX_BOUNCE_THRESHOLD -10 m/s
        Assert.That(NpcDeathPush.SleepSpeed, Is.EqualTo(PhysXScene.SleepSpeed), "the push box's turn is frozen: its energy is its speed's");
        Assert.That(NpcDeathPush.SleepMs, Is.EqualTo(PhysXScene.WakeMs));
    }

    [Test]
    public void ABoxSleepsUnderTheEnergyThreshold()
    {
        var half = new Vector3(74.5f, 74.5f, 74.5f);   // a 150 cm crate
        Assert.That(PhysXScene.Sleepy(new Vector3(0, 9.9f, 0), Vector3.Zero, half), Is.True);
        Assert.That(PhysXScene.Sleepy(new Vector3(0, 10.1f, 0), Vector3.Zero, half), Is.False);
        Assert.That(PhysXScene.Sleepy(new Vector3(14f, 0, 0), Vector3.Zero, half), Is.False, "under the 0.15 m/s velocity threshold, over the energy");
        // I/m about an axis = (74.5² + 74.5²) / 3 = 3700 cm²: 0.16 rad/s is the limit
        Assert.That(PhysXScene.Sleepy(Vector3.Zero, new Vector3(0, 0, 0.15f), half), Is.True);
        Assert.That(PhysXScene.Sleepy(Vector3.Zero, new Vector3(0, 0, 0.17f), half), Is.False);
        Assert.That(PhysXScene.Sleepy(new Vector3(7f, 0, 0), new Vector3(0, 0, 0.12f), half), Is.False, "speed and spin add up");
    }

    [Test]
    public void ABodyBouncesOnlyWhileAPointMayCloseAtTheThreshold()
    {
        // the field's gravity over Godot's most physics steps a rendered frame runs (8 at 60 Hz): 533 units/s
        float gain = PhysXScene.GravityGain(4000f, 8, 60);
        Assert.That(gain, Is.EqualTo(4000f * 8f / 60f).Within(1e-3f));
        Assert.That(PhysXScene.MayBounce(0f, 0f, 130f, gain), Is.False, "a resting box");
        Assert.That(PhysXScene.MayBounce(10f, 0.14f, 130f, gain), Is.False, "a box at the sleep speed and spin");
        Assert.That(PhysXScene.MayBounce(400f, 0f, 130f, gain), Is.False);
        Assert.That(PhysXScene.MayBounce(1000f, 0f, 130f, 0f), Is.True, "at the threshold");
        Assert.That(PhysXScene.MayBounce(470f, 0f, 130f, gain), Is.True, "a hitch's steps of gravity may bring it to the threshold before the next read");
        Assert.That(PhysXScene.MayBounce(300f, 3f, 130f, gain), Is.True, "a corner of a spinning box");
        Assert.That(PhysXScene.MayBounce(300f, 0f, 130f, gain), Is.False, "the same box without the spin");
    }

    [Test]
    public void TheGravityGainCoversAtLeastOneStep()
    {
        Assert.That(PhysXScene.GravityGain(4000f, 0, 60), Is.EqualTo(4000f / 60f).Within(1e-3f));
        Assert.That(PhysXScene.GravityGain(4000f, 8, 0), Is.EqualTo(0f));
    }
}
