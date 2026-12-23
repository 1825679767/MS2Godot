using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The marker carry every PCBase runs (PCBase::vfunc_68, pcbase.cpp:1797-1817), the markers' once-a-frame update
/// before the actors (worldservice_1.cpp:9648-9655, gameobject.cpp:307-312), and which field models keep their NIF PhysX
/// meshes (PropService.cpp:445-452).</summary>
public class PlatformCarryTests
{
    static (BreakableObjects, BreakableObjects.Marker) OnePlatform()
    {
        var b = new BreakableObjects();
        b.AttachField(new[] { FieldObjectStatesTests.Platform("p") });
        return (b, b.Find("p"));
    }

    [Test]
    public void TheFirstFrameOnAMarkerOnlyRemembersItsPosition()
    {
        var (b, _) = OnePlatform();
        var c = new PlatformCarry();
        b.Update(1500, 1500);
        Assert.That(c.Step(b, "p", out var d), Is.False);
        Assert.That(d, Is.EqualTo(default(Vec3)));
    }

    [Test]
    public void TheMarkersChangeSinceTheLastFrameIsTheCarry()
    {
        // 150 up in 1 s after a 1 s wait: 1500 -> z 375, 2000 -> z 450; the end wait holds it; 7500 -> back at 375
        var (b, _) = OnePlatform();
        var c = new PlatformCarry();
        b.Update(1500, 1500);
        c.Step(b, "p", out _);
        b.Update(2000, 2000);
        Assert.That(c.Step(b, "p", out var up), Is.True);
        Assert.That(up, Is.EqualTo(new Vec3(0, 0, 75)));
        Assert.That(PlatformCarry.SetsAtOnce(up), Is.True, "an upward change sets the position at once");
        b.Update(3000, 3000);
        Assert.That(c.Step(b, "p", out var still), Is.False, "a marker in its wait pushes nothing");
        Assert.That(still, Is.EqualTo(default(Vec3)));
        b.Update(7500, 7500);
        Assert.That(c.Step(b, "p", out var down), Is.True);
        Assert.That(down, Is.EqualTo(new Vec3(0, 0, -75)));
        Assert.That(PlatformCarry.SetsAtOnce(down), Is.False, "a downward change joins the controller move");
        Assert.That(PlatformCarry.SetsAtOnce(new Vec3(10, -5, 0)), Is.False, "a flat change joins the controller move");
    }

    [Test]
    public void OnlyARisingMarkerWithItsTopAtTheFeetAsksForTheRay()
    {
        // PCBase::FUN_141678360 (pcbase.cpp:4060-4092): the ray runs from 50 above the feet down to them
        var e = FieldObjectStatesTests.Platform("p");
        e.Raw.Props["NxCollision"] = "True";
        e.Raw.Props["ShapeDimensions"] = "150, 150, 150";
        var b = new BreakableObjects();
        b.AttachField(new[] { e });
        var m = b.Find("p");
        b.Update(1500, 1500);                       // on its way up, z 375
        double top = PlatformRise.Top(m);
        Assert.That(top, Is.EqualTo(525));
        Vec3 Feet(double z, double x = 100) => new(x, 200, z);
        Assert.That(PlatformRise.Under(b, Feet(top)), Is.True, "the top at the feet");
        Assert.That(PlatformRise.Under(b, Feet(top - 49)), Is.True, "49 above the feet");
        Assert.That(PlatformRise.Under(b, Feet(top - 60)), Is.False, "above the ray's start");
        Assert.That(PlatformRise.Under(b, Feet(top + 5)), Is.False, "below the feet");
        Assert.That(PlatformRise.Under(b, Feet(top, 400)), Is.False, "beside it");
        Assert.That(PlatformRise.Under(null, Feet(top)), Is.False);
        Assert.That(PlatformRise.Lift(m, 20), Is.EqualTo(535f), "the top + 10");
        Assert.That(PlatformRise.Lift(m, 51), Is.Null, "past the ray's 50");
        Assert.That(PlatformRise.Lift(null, 20), Is.Null, "the ray hit something that is no marker");

        b.Update(3000, 3000);                       // arrived: still the way of the last frame
        b.Update(3100, 3100);                       // its wait at the end
        Assert.That(PlatformRise.Under(b, Feet(PlatformRise.Top(m))), Is.False, "standing");
        b.Update(7500, 7500);                       // on its way back
        Assert.That(PlatformRise.Under(b, Feet(PlatformRise.Top(m))), Is.False, "going down");
        Assert.That(PlatformRise.Lift(m, 20), Is.Null);
        Assert.That(PlatformRise.Under(new BreakableObjects(), Feet(top)), Is.False, "a field without markers");
    }

    [Test]
    public void ARideOffTakesTheRideesAnchorAsItWas()
    {
        // PCBase::vfunc_121 (pcbase.cpp:3373-3374): the rider's m_unk_ae0 / m_posAE8 become the ridee's as they are, so its
        // first frame carries the marker's move since the ridee's last frame (CopyFrom would read the position now)
        var (b, _) = OnePlatform();
        var ridee = new PlatformCarry();
        var rider = new PlatformCarry();
        b.Update(1200, 1200);
        ridee.Step(b, "p", out _);
        b.Update(1500, 1500);                       // the marker went up 45 since the ridee's step
        rider.Take(ridee);
        Assert.That(rider.Id, Is.EqualTo("p"));
        Assert.That(rider.Step(b, "p", out var d), Is.True);
        Assert.That(d, Is.EqualTo(new Vec3(0, 0, 45)), "the move since the ridee's last frame");

        rider.Take(new PlatformCarry());            // a ridee anchored to nothing leaves the rider anchored to nothing
        Assert.That(rider.Id, Is.Null);
    }

    [Test]
    public void ARideeSeatCopiesTheRideesMarkerWithItsPositionNow()
    {
        // FUN_14166ebf0: the own pc on a ridee's seat takes the ridee's marker; the next step carries only the move after it
        var (b, _) = OnePlatform();
        var ridee = new PlatformCarry();
        var pc = new PlatformCarry();
        b.Update(1200, 1200);
        ridee.Step(b, "p", out _);
        b.Update(1500, 1500);                       // the marker went up 45 since the ridee's step (rising 150 per s)
        pc.CopyFrom(ridee, b);
        b.Update(1600, 1600);
        Assert.That(pc.Step(b, "p", out var d), Is.True);
        Assert.That(d, Is.EqualTo(new Vec3(0, 0, 15)), "only the move since the copy");

        var off = new PlatformCarry();
        off.Step(b, "p", out _);
        off.CopyFrom(new PlatformCarry(), b);       // a ridee on no marker leaves the carry as it was
        b.Update(1700, 1700);
        Assert.That(off.Step(b, "p", out var kept), Is.True);
        Assert.That(kept, Is.EqualTo(new Vec3(0, 0, 15)));
    }

    [Test]
    public void LeavingTheMarkerOrStandingOnAnotherStartsOver()
    {
        var b = new BreakableObjects();
        b.AttachField(new[] { FieldObjectStatesTests.Platform("p"), FieldObjectStatesTests.Platform("q", dist: "300") });
        var c = new PlatformCarry();
        b.Update(1500, 1500);
        c.Step(b, "p", out _);
        b.Update(1600, 1600);
        Assert.That(c.Step(b, "q", out _), Is.False, "another marker: its first frame");
        b.Update(1700, 1700);
        Assert.That(c.Step(b, null, out _), Is.False, "off every marker");
        b.Update(1800, 1800);
        Assert.That(c.Step(b, "q", out _), Is.False, "back on q after a frame off it: a first frame again");
        Assert.That(c.Step(b, "nothere", out _), Is.False, "a name with no marker");
        b.Update(1900, 1900);
        Assert.That(c.Step(b, "q", out var d), Is.False, "after a name with no marker: a first frame again");
        Assert.That(d, Is.EqualTo(default(Vec3)));
        Assert.That(c.Step(null, "q", out _), Is.False, "no markers at all");
    }

    [Test]
    public void TheMarkersMoveOncePerFrameWhoeverAsksFirst()
    {
        // the field, the remote layer and the own PC's frame all reach the same markers: only the first call in a frame steps them
        var (b, m) = OnePlatform();
        b.UpdateOnce(7, 1500, 1500);
        Assert.That(m.Position.Z, Is.EqualTo(375.0));
        b.UpdateOnce(7, 2000, 2000);
        Assert.That(m.Position.Z, Is.EqualTo(375.0), "the same frame again");
        b.UpdateOnce(8, 2000, 2000);
        Assert.That(m.Position.Z, Is.EqualTo(450.0), "the next frame");
    }

    [Test]
    public void ACarryStepAllocatesNothing()
    {
        var (b, _) = OnePlatform();
        var c = new PlatformCarry();
        b.UpdateOnce(0, 1500, 1500);
        c.Step(b, "p", out _);
        ulong f = 1;
        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 200; i++) { b.UpdateOnce(f, 1500 + (long)f, 1500 + (int)f); c.Step(b, "p", out _); f++; }
        });
        Assert.That(bytes, Is.EqualTo(0));
    }

    [Test]
    public void OnlyAModelWithPhysXPropKeepsItsNifMeshes()
    {
        static FieldEntity Of(params string[] mixins)
        {
            var flat = new FlatModel { Name = "m" };
            foreach (var x in mixins) flat.Mixins.Add(x);
            return new FieldEntity { Raw = new XEntity { Id = "e", ModelName = "m", Name = "e" }, Flat = flat };
        }
        Assert.That(FieldCollision.NifPhysX(Of("MS2Breakable")), Is.False);
        Assert.That(FieldCollision.NifPhysX(Of("MS2Breakable", "PhysXProp")), Is.True);
        Assert.That(FieldCollision.NifPhysX(Of("PhysXProp")), Is.True);
        // the HandleSceneGraphAddedMessage test is the model's PhysXProp alone, not the breakable mixin
        Assert.That(FieldCollision.NifPhysX(Of()), Is.False);
        Assert.That(FieldCollision.NifPhysX(Of("MS2InteractObject", "MS2InteractDisplay", "MS2Decal")), Is.False);
        Assert.That(FieldCollision.NifPhysX(Of("EffectMesh", "Portal")), Is.False);
    }

    [Test]
    public void ARecordsMarkerAnchorsTheCarryAtTheMarkersPositionThen()
    {
        // FUN_141678290 from a record's m_str88 (statemanager.cpp:610-620): the next frame carries the marker's move since then
        var (b, m) = OnePlatform();
        var c = new PlatformCarry();
        b.Update(1500, 1500);
        c.Anchor("p", m.Position);
        Assert.That(c.Id, Is.EqualTo("p"));
        b.Update(2000, 2000);
        Assert.That(c.Step(b, "p", out var up), Is.True, "the anchor is the last frame's marker");
        Assert.That(up, Is.EqualTo(new Vec3(0, 0, 75)));
    }

    [Test]
    public void TheRecordCarriesTheOwnMarkersNameAndTheOffsetFromIt()
    {
        // mypc.cpp:2336-2351: m_str88 = the lowercased name, m_pos78 = vfunc_18() - the marker's Position
        var (b, m) = OnePlatform();
        var c = new PlatformCarry();
        Assert.That(c.RecordMarker(b, new Vec3(1, 2, 3), out var none, out _), Is.False, "no own marker");
        Assert.That(none, Is.Null);
        b.Update(1500, 1500);
        c.Step(b, "P", out _);
        var feet = new Vec3(110, 190, 400);
        Assert.That(c.RecordMarker(b, feet, out var name, out var offset), Is.True);
        Assert.That(name, Is.EqualTo("p"), "the lowercased name FindMarkerByName finds");
        Assert.That(offset, Is.EqualTo(feet - m.Position));
        Assert.That(c.RecordMarker(new BreakableObjects(), feet, out _, out _), Is.False, "a marker the field no longer finds");
        c.Step(b, null, out _);
        Assert.That(c.RecordMarker(b, feet, out _, out _), Is.False, "off the marker");
    }
}
