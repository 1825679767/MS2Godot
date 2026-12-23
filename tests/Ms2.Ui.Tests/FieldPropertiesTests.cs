using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The field's properties by kind (WorldService m_780: ReadFieldProperties, AddFieldProperty, RemoveFieldProperty,
/// ClearFieldProperties, worldservice_1.cpp:5322-5378), the sight range FUN_141bd6810 copies (worldservice_1.cpp:7783) and
/// IsOutsideSightRange (worldservice_1.cpp:7956).</summary>
public class FieldPropertiesTests
{
    static FieldProperty.SightRange Sight(float range) => new(range, range, range, 115, true, 45, false);

    [Test]
    public void AListOrAnAddSetsEachKindAndARemoveDropsIt()
    {
        var f = new FieldProperties();
        Assert.That((f.SightRange, f.Weather), Is.EqualTo(((float?)null, (byte)0)));
        f.Apply(new FieldPropertyMessage.List(new FieldProperty[] { Sight(900), new FieldProperty.Weather(3), new FieldProperty.Gravity(2) }));
        Assert.That((f.SightRange, f.Weather, f.Count), Is.EqualTo(((float?)900, (byte)3, 3)));
        // a later list or add replaces the kind's entry and keeps the others (the list does not clear first)
        f.Apply(new FieldPropertyMessage.List(new FieldProperty[] { new FieldProperty.Weather(5) }));
        f.Apply(new FieldPropertyMessage.Add(Sight(1500)));
        Assert.That((f.SightRange, f.Weather, f.Count), Is.EqualTo(((float?)1500, (byte)5, 3)));
        Assert.That(f.Find(1), Is.EqualTo(new FieldProperty.Gravity(2)));
        f.Apply(new FieldPropertyMessage.Remove(6));
        f.Apply(new FieldPropertyMessage.Remove(7));
        f.Apply(new FieldPropertyMessage.Remove(9));   // not there: nothing
        f.Apply(null);
        Assert.That((f.SightRange, f.Weather, f.Count), Is.EqualTo(((float?)null, (byte)0, 1)));
        f.Clear();
        Assert.That(f.Count, Is.EqualTo(0));
    }

    [Test]
    public void OutsideTheSightRangeIsFartherThanTheRangeFromTheLocalPlayer()
    {
        var at = new Vector3(300, 400, 0);   // 500 from the origin
        Assert.That(new FieldSight(499, Vector3.Zero).IsOutside(at), Is.True);
        Assert.That(new FieldSight(500, Vector3.Zero).IsOutside(at), Is.False, "farther than, not as far as");
        Assert.That(new FieldSight(null, Vector3.Zero).IsOutside(at), Is.False, "no range");
        Assert.That(new FieldSight(1, null).IsOutside(at), Is.False, "no local player");
        Assert.That(default(FieldSight).IsOutside(at), Is.False);
    }

    sealed class Lights : IFieldLights
    {
        public Vector3 Ambient { get; set; } = new(0.5f, 0.5f, 0.5f);
        public Vector3 Sun { get; set; } = new(1, 1, 1);
    }

    static FieldProperty.AmbientLight Amb(byte r, byte g, byte b, bool fade, float seconds) => new(r, g, b, fade, seconds);
    static FieldProperty.DirectionalLight Dir(byte r, byte g, byte b, bool fade, float seconds) => new(r, g, b, 9, 9, 9, fade, seconds);

    [Test]
    public void ALightRecordWithoutTheFlagSetsTheColourAtOnce()
    {
        var f = new FieldProperties { Lights = new Lights() };
        var l = (Lights)f.Lights;
        f.Apply(new FieldPropertyMessage.Add(Amb(255, 51, 0, false, 5)));
        Assert.That(l.Ambient, Is.EqualTo(new Vector3(1f, 0.2f, 0f)));
        // the sun takes the first rgb; the second is unused (fieldpropertycli.cpp:235-236)
        f.Apply(new FieldPropertyMessage.Add(new FieldProperty.DirectionalLight(0, 255, 102, 200, 200, 200, false, 0)));
        Assert.That(l.Sun, Is.EqualTo(new Vector3(0f, 1f, 0.4f)));
        f.StepLights(10);
        Assert.That((l.Ambient, l.Sun), Is.EqualTo((new Vector3(1f, 0.2f, 0f), new Vector3(0f, 1f, 0.4f))), "no fade runs");
    }

    [Test]
    public void ALightRecordWithTheFlagFadesFromTheColourItHadOverTheSeconds()
    {
        var f = new FieldProperties { Lights = new Lights() };
        var l = (Lights)f.Lights;
        f.Apply(new FieldPropertyMessage.Add(Amb(255, 255, 255, true, 4)));
        Assert.That(l.Ambient, Is.EqualTo(new Vector3(0.5f, 0.5f, 0.5f)), "the apply itself changes nothing");
        f.StepLights(1);   // a quarter: 0.5 + 0.25 * (1 - 0.5)
        Assert.That(l.Ambient.X, Is.EqualTo(0.625f).Within(1e-6));
        f.StepLights(2);   // three quarters
        Assert.That(l.Ambient.X, Is.EqualTo(0.875f).Within(1e-6));
        f.StepLights(1);   // seconds == elapsed: the target is set, not the lerp at 1
        Assert.That(l.Ambient, Is.EqualTo(Vector3.One));
        l.Ambient = new Vector3(0.1f, 0.2f, 0.3f);
        f.StepLights(1);
        Assert.That(l.Ambient, Is.EqualTo(new Vector3(0.1f, 0.2f, 0.3f)), "the fade has ended: nothing moves it again");
    }

    /// <summary>Lights whose own colour a day and night cycle tints (to half): a fade back to the own colour ends on the tint.</summary>
    sealed class TintedLights : IFieldLights
    {
        public static readonly Vector3 Own = LightFade.Rgb(102, 153, 204);
        public Vector3 Ambient { get; set; } = Own * 0.5f;
        public Vector3 Sun { get; set; } = Own * 0.5f;
        public Vector3 AmbientTarget(Vector3 set) => set == Own ? set * 0.5f : set;
        public Vector3 SunTarget(Vector3 set) => set == Own ? set * 0.5f : set;
    }

    [Test]
    public void AFadeBackToTheFieldsOwnColourMovesTowardsTheCyclesTintAndEndsOnTheOwnColour()
    {
        var f = new FieldProperties { Lights = new TintedLights() };
        var l = (TintedLights)f.Lights;
        f.Apply(new FieldPropertyMessage.Add(Amb(255, 0, 0, false, 0)));
        f.Apply(new FieldPropertyMessage.Add(Dir(255, 0, 0, false, 0)));
        Assert.That((l.Ambient, l.Sun), Is.EqualTo((Vector3.UnitX, Vector3.UnitX)));
        // the own colour back over 2 s: the frames head for the tint (half of it), not the own colour
        f.Apply(new FieldPropertyMessage.List(new FieldProperty[] { Amb(102, 153, 204, true, 2), Dir(102, 153, 204, true, 2) }));
        var tint = TintedLights.Own * 0.5f;
        f.StepLights(1.5f);
        Assert.That(Vector3.Distance(l.Ambient, Vector3.Lerp(Vector3.UnitX, tint, 0.75f)), Is.LessThan(1e-6f));
        Assert.That(Vector3.Distance(l.Sun, Vector3.Lerp(Vector3.UnitX, tint, 0.75f)), Is.LessThan(1e-6f));
        // the end sets the own colour itself, so the lights' owner hands it back to the cycle, which shows the tint the fade reached
        f.StepLights(0.5f);
        Assert.That((l.Ambient, l.Sun), Is.EqualTo((TintedLights.Own, TintedLights.Own)));
        // a fade to any other colour ends on that colour, as before
        f.Apply(new FieldPropertyMessage.Add(Amb(0, 255, 0, true, 1)));
        f.StepLights(1);
        Assert.That(l.Ambient, Is.EqualTo(Vector3.UnitY));
    }

    [Test]
    public void ASunFadeMovesTheSunAndLeavesTheAmbientAlone()
    {
        var f = new FieldProperties { Lights = new Lights() };
        var l = (Lights)f.Lights;
        f.Apply(new FieldPropertyMessage.List(new FieldProperty[] { Dir(0, 0, 0, true, 2), Amb(0, 0, 0, false, 0) }));
        Assert.That((l.Sun, l.Ambient), Is.EqualTo((Vector3.One, Vector3.Zero)));
        f.StepLights(0.5f);
        Assert.That(l.Sun, Is.EqualTo(new Vector3(0.75f)));
        f.StepLights(5);
        Assert.That(l.Sun, Is.EqualTo(Vector3.Zero));
    }

    [Test]
    public void AFlagWithZeroSecondsSetsTheColourOnTheFirstStep()
    {
        var f = new FieldProperties { Lights = new Lights() };
        f.Apply(new FieldPropertyMessage.Add(Amb(255, 0, 0, true, 0)));
        f.StepLights(0.016f);
        Assert.That(((Lights)f.Lights).Ambient, Is.EqualTo(new Vector3(1, 0, 0)));
    }

    [Test]
    public void ARemoveStopsARunningFadeAndKeepsTheColourItHas()
    {
        // neither light class overrides the unapply: vfunc_5 is FieldProperty's empty one (fieldpropertycli.h:12-22)
        var f = new FieldProperties { Lights = new Lights() };
        var l = (Lights)f.Lights;
        f.Apply(new FieldPropertyMessage.Add(Amb(255, 255, 255, true, 4)));
        f.StepLights(1);
        f.Apply(new FieldPropertyMessage.Remove(8));
        f.StepLights(10);
        Assert.That(l.Ambient.X, Is.EqualTo(0.625f).Within(1e-6));
        Assert.That(f.Find(8), Is.Null);
    }

    [Test]
    public void ANewRecordStartsANewFadeFromTheColourOfTheMoment()
    {
        var f = new FieldProperties { Lights = new Lights() };
        var l = (Lights)f.Lights;
        f.Apply(new FieldPropertyMessage.Add(Amb(255, 255, 255, true, 4)));
        f.StepLights(2);   // 0.75
        f.Apply(new FieldPropertyMessage.Add(Amb(0, 0, 0, true, 2)));
        f.StepLights(1);
        Assert.That(l.Ambient.X, Is.EqualTo(0.375f).Within(1e-6), "from 0.75 to 0 over 2 s, half way");
    }

    [Test]
    public void ALightRecordWithoutAFieldDoesNothingUntilTheLightsAreSet()
    {
        var f = new FieldProperties();
        f.Apply(new FieldPropertyMessage.Add(Amb(255, 0, 0, false, 0)));
        f.StepLights(1);
        Assert.That(f.Find(8), Is.Not.Null, "the record is kept");
        var l = new Lights();
        f.Lights = l;   // the field is built: the stored record applies
        Assert.That(l.Ambient, Is.EqualTo(new Vector3(1, 0, 0)));
        f.Clear();
        Assert.That((f.Lights, f.Count), Is.EqualTo(((IFieldLights)null, 0)));
        Assert.That(l.Ambient, Is.EqualTo(new Vector3(1, 0, 0)), "a clear leaves the light as it is");
    }

    [Test]
    public void OnlyTheKindsWithAnApplyCountAsApplied()
    {
        // fieldpropertycli.cpp: all 11 client field properties (gravity 1, music concert 2, hide 3, pc lock 4,
        // tag symbols 5, sight range 6, weather 7, ambient/directional lights 8-9, local cameras 10, photo studio 11)
        var applied = Enumerable.Range(0, 13).Where(k => FieldProperties.Applies((byte)k)).ToArray();
        Assert.That(applied, Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 }));
    }

    sealed class Scene : IFieldScene
    {
        public bool Has = true;
        public readonly List<float> Set = new();
        public bool SetGravity(float z) { if (Has) Set.Add(z); return Has; }
    }

    [Test]
    public void AGravityRecordSetsTheSceneGravityAndARemoveKeepsIt()
    {
        var f = new FieldProperties();
        // before the field is built: stored, applied when the scene is set (the enter's list comes first)
        f.Apply(new FieldPropertyMessage.List(new FieldProperty[] { new FieldProperty.Gravity(-25f) }));
        var s = new Scene();
        f.Scene = s;
        Assert.That(s.Set, Is.EqualTo(new[] { -25f }));
        f.Apply(new FieldPropertyMessage.Add(new FieldProperty.Gravity(-9.8f)));
        Assert.That(s.Set, Is.EqualTo(new[] { -25f, -9.8f }));
        // FieldPropertyGravityCli has no unapply (fieldpropertycli.h:15): the remove drops the record only
        f.Apply(new FieldPropertyMessage.Remove(1));
        Assert.That((s.Set.Count, f.Find(1)), Is.EqualTo((2, (FieldProperty)null)));
        // other kinds do not touch the gravity
        f.Apply(new FieldPropertyMessage.Add(new FieldProperty.Weather(2)));
        Assert.That(s.Set.Count, Is.EqualTo(2));
        // a new field: no old record applies to its scene
        f.Apply(new FieldPropertyMessage.Add(new FieldProperty.Gravity(-39f)));
        f.Clear();
        var next = new Scene();
        f.Scene = next;
        Assert.That(next.Set, Is.Empty);
    }

    /// <summary>Nothing puts a field's gravity back when the property goes, so a field that had one is not kept over a channel
    /// change; the kinds that end with their record do not count.</summary>
    [Test]
    public void AnAppliedGravityMarksTheFieldAsChangedUntilItGoes()
    {
        var f = new FieldProperties();
        f.Apply(new FieldPropertyMessage.Add(new FieldProperty.Gravity(-25f)));
        Assert.That(f.ChangedField, Is.False, "stored only: no field yet");
        f.Scene = new Scene();
        Assert.That(f.ChangedField, Is.True, "applied when the scene came");
        f.Apply(new FieldPropertyMessage.Remove(1));
        Assert.That(f.ChangedField, Is.True, "the remove does not put the gravity back");
        f.Clear();
        Assert.That(f.ChangedField, Is.False, "the field went");
        f.Scene = new Scene();
        f.Apply(new FieldPropertyMessage.List(new FieldProperty[] { new FieldProperty.Weather(2), Sight(900) }));
        Assert.That(f.ChangedField, Is.False);
    }

    [Test]
    public void AnAppliedLightMarksTheFieldAsChangedUntilItGoes([Values] bool sun, [Values] bool fade)
    {
        FieldProperty light = sun ? Dir(255, 0, 0, fade, 2) : Amb(255, 0, 0, fade, 2);
        var f = new FieldProperties { Scene = new Scene() };
        f.Apply(new FieldPropertyMessage.Add(light));
        Assert.That(f.ChangedField, Is.False, "stored only: no lights yet");
        f = new FieldProperties { Scene = new Scene(), Lights = new Lights() };
        f.Apply(new FieldPropertyMessage.Add(new FieldProperty.Weather(2)));
        Assert.That(f.ChangedField, Is.False);
        f.Apply(new FieldPropertyMessage.Add(light));
        Assert.That(f.ChangedField, Is.True);
        f.Apply(new FieldPropertyMessage.Remove(light.Kind));
        Assert.That(f.ChangedField, Is.True, "the remove does not put the colour back");
        f.Clear();
        Assert.That(f.ChangedField, Is.False, "the field went");
    }
}
